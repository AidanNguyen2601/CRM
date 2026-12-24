using CRM.Web.Data;
using CRM.Web.Models.Entities;
using CRM.Web.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Infrastructure;

/// <summary>Một dòng tồn kho: tồn sổ sách, đang giữ cho đơn hàng đã xác nhận, khả dụng</summary>
public record StockRow(int ProductId, string Code, string Name, string Unit, decimal OnHand, decimal Reserved, decimal? MinStock, decimal CostPrice)
{
    public decimal Available => OnHand - Reserved;
    public bool IsLow => MinStock.HasValue && Available < MinStock.Value;
    public decimal Value => Math.Round(OnHand * CostPrice, 0);
}

/// <summary>
/// Tồn kho tính từ sổ biến động (StockMovements). Hàng đang giữ = phần chưa giao của đơn hàng đã xác nhận.
/// Phiếu kho ghi sổ ngay khi lưu; hủy phiếu bằng bút toán đảo. Không cho tồn âm.
/// </summary>
public class InventoryService
{
    private readonly CrmDbContext _db;
    public InventoryService(CrmDbContext db) => _db = db;

    public static string Prefix(StockDocKind k) => k switch { StockDocKind.Receipt => "NK", StockDocKind.Issue => "XK", StockDocKind.Adjustment => "KK", StockDocKind.Return => "TH", StockDocKind.SupplierReturn => "TN", _ => "CK" };

    public async Task<string> NextDocNumberAsync(StockDocKind kind)
    {
        var p = $"{Prefix(kind)}-{DateTime.Today:yyyy}-";
        var n = await _db.StockDocuments.CountAsync(x => x.Number.StartsWith(p)) + 1;
        string no;
        do no = $"{p}{n++:0000}"; while (await _db.StockDocuments.AnyAsync(x => x.Number == no));
        return no;
    }

    /// <summary>Tồn sổ sách theo (sản phẩm, kho)</summary>
    public async Task<Dictionary<(int Product, int Warehouse), decimal>> OnHandAsync(ICollection<int>? productIds = null, int? warehouseId = null)
    {
        var q = _db.StockMovements.AsQueryable();
        if (productIds != null) q = q.Where(m => productIds.Contains(m.ProductId));
        if (warehouseId.HasValue) q = q.Where(m => m.WarehouseId == warehouseId);
        return (await q.GroupBy(m => new { m.ProductId, m.WarehouseId }).Select(g => new { g.Key.ProductId, g.Key.WarehouseId, Q = g.Sum(m => m.Quantity) }).ToListAsync())
            .ToDictionary(x => (x.ProductId, x.WarehouseId), x => x.Q);
    }

    /// <summary>Hàng đang giữ cho đơn đã xác nhận (phần chưa giao) theo (sản phẩm, kho xuất của đơn; 0 = đơn chưa chọn kho)</summary>
    public async Task<Dictionary<(int Product, int Warehouse), decimal>> ReservedAsync(ICollection<int>? productIds = null)
    {
        var q = _db.SalesOrderLines.IgnoreQueryFilters().Where(l => l.IsStockItem && l.ProductId != null && l.Quantity > l.DeliveredQty
            && (l.SalesOrder!.Status == SalesOrderStatus.Confirmed || l.SalesOrder.Status == SalesOrderStatus.PartiallyDelivered));
        if (productIds != null) q = q.Where(l => productIds.Contains(l.ProductId!.Value));
        return (await q.GroupBy(l => new { P = l.ProductId!.Value, W = l.SalesOrder!.WarehouseId ?? 0 }).Select(g => new { g.Key.P, g.Key.W, Q = g.Sum(l => l.Quantity - l.DeliveredQty) }).ToListAsync())
            .ToDictionary(x => (x.P, x.W), x => x.Q);
    }

    /// <summary>Tồn khả dụng (mọi kho) theo sản phẩm</summary>
    public async Task<Dictionary<int, decimal>> AvailableAsync(ICollection<int> productIds)
    {
        var on = await OnHandAsync(productIds);
        var res = await ReservedAsync(productIds);
        return productIds.Distinct().ToDictionary(p => p, p => on.Where(x => x.Key.Product == p).Sum(x => x.Value) - res.Where(x => x.Key.Product == p).Sum(x => x.Value));
    }

    /// <summary>Bảng tồn kho (hàng hoá đang kinh doanh hoặc còn tồn); warehouseId = null: cộng mọi kho</summary>
    public async Task<List<StockRow>> RowsAsync(int? warehouseId, string? keyword, bool lowOnly)
    {
        var products = _db.Products.AsNoTracking().Where(p => p.Type == ProductType.Goods);
        if (!string.IsNullOrWhiteSpace(keyword)) { var k = keyword.Trim(); products = products.Where(p => p.Name.Contains(k) || p.Code.Contains(k)); }
        var list = await products.OrderBy(p => p.Name).Select(p => new { p.Id, p.Code, p.Name, p.Unit, p.MinStock, p.CostPrice, p.IsActive }).ToListAsync();
        var ids = list.Select(p => p.Id).ToList();
        var on = await OnHandAsync(ids, warehouseId);
        var res = await ReservedAsync(ids);
        var onBy = on.GroupBy(x => x.Key.Product).ToDictionary(g => g.Key, g => g.Sum(x => x.Value));
        var resBy = res.Where(x => warehouseId == null || x.Key.Warehouse == warehouseId).GroupBy(x => x.Key.Product).ToDictionary(g => g.Key, g => g.Sum(x => x.Value));
        var rows = list.Select(p => (p.IsActive, Row: new StockRow(p.Id, p.Code, p.Name, p.Unit, onBy.GetValueOrDefault(p.Id), resBy.GetValueOrDefault(p.Id), p.MinStock, p.CostPrice)))
            .Where(x => x.IsActive || x.Row.OnHand != 0 || x.Row.Reserved != 0).Select(x => x.Row).ToList();
        return lowOnly ? rows.Where(r => r.IsLow || r.Available < 0).ToList() : rows;
    }

    /// <summary>
    /// Ghi sổ phiếu kho mới: nhập (+, cập nhật giá vốn bình quân khi có đơn giá), xuất khác (−), chuyển kho (− kho đi, + kho đến),
    /// kiểm kê (ghi chênh lệch thực tế − sổ sách). Trả về lỗi nếu không hợp lệ (không lưu gì).
    /// </summary>
    public async Task<string?> PostAsync(StockDocument doc, int userId)
    {
        doc.Lines = doc.Lines.Where(l => l.ProductId > 0 && (doc.Kind == StockDocKind.Adjustment ? l.CountedQty.HasValue : l.Quantity != 0)).ToList();
        if (doc.Lines.Count == 0) return I18n.T("Phiếu kho cần ít nhất một dòng hàng.");
        if (doc.DocDate.Date > DateTime.Today) return I18n.T("Ngày chứng từ không được ở tương lai.");
        if (!await _db.Warehouses.AnyAsync(w => w.Id == doc.WarehouseId && w.IsActive)) return I18n.T("Chọn kho.");
        if (doc.Kind == StockDocKind.Transfer)
        {
            if (doc.ToWarehouseId == null || doc.ToWarehouseId == doc.WarehouseId || !await _db.Warehouses.AnyAsync(w => w.Id == doc.ToWarehouseId && w.IsActive))
                return I18n.T("Chọn kho nhận khác kho chuyển.");
        }
        else doc.ToWarehouseId = null;
        var ids = doc.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await _db.Products.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        if (products.Count != ids.Count || products.Values.Any(p => p.Type != ProductType.Goods)) return I18n.T("Chỉ hàng hoá mới quản lý tồn kho.");
        if (doc.Kind == StockDocKind.Adjustment && doc.Lines.GroupBy(l => l.ProductId).Any(g => g.Count() > 1)) return I18n.T("Mỗi mặt hàng chỉ nhập một dòng khi kiểm kê.");
        if (doc.Kind != StockDocKind.Adjustment && doc.Lines.Any(l => l.Quantity <= 0)) return I18n.T("Số lượng phải lớn hơn 0.");
        if (doc.Lines.Any(l => l.CountedQty < 0 || l.UnitCost < 0)) return I18n.T("Số lượng / đơn giá không hợp lệ.");

        var on = await OnHandAsync(ids, doc.WarehouseId);
        decimal Here(int p) => on.GetValueOrDefault((p, doc.WarehouseId));
        if (doc.Kind is StockDocKind.Issue or StockDocKind.Transfer or StockDocKind.SupplierReturn)
        {
            var short_ = doc.Lines.GroupBy(l => l.ProductId).Where(g => g.Sum(l => l.Quantity) > Here(g.Key))
                .Select(g => I18n.T("{0} (tồn {1}, cần {2})", products[g.Key].Name, Here(g.Key).ToQty(), g.Sum(l => l.Quantity).ToQty())).ToList();
            if (short_.Count > 0) return I18n.T("Không đủ hàng trong kho: {0}", string.Join("; ", short_));
        }
        if (doc.Kind == StockDocKind.Adjustment)
        {
            foreach (var l in doc.Lines) l.Quantity = l.CountedQty!.Value - Here(l.ProductId);
            doc.Lines = doc.Lines.Where(l => l.Quantity != 0).ToList();
            if (doc.Lines.Count == 0) return I18n.T("Số đếm thực tế khớp sổ sách – không có chênh lệch để ghi.");
        }
        if (doc.Kind == StockDocKind.Receipt)
        {
            // Giá vốn bình quân gia quyền trên tồn toàn công ty
            var all = await OnHandAsync(ids);
            foreach (var g in doc.Lines.Where(l => l.UnitCost > 0).GroupBy(l => l.ProductId))
            {
                var p = products[g.Key];
                var before = Math.Max(0, all.Where(x => x.Key.Product == g.Key).Sum(x => x.Value));
                var qty = g.Sum(l => l.Quantity);
                var cost = g.Sum(l => l.Quantity * l.UnitCost!.Value);
                p.CostPrice = before + qty <= 0 ? p.CostPrice : Math.Round((before * p.CostPrice + cost) / (before + qty), 0);
            }
        }
        doc.Number = await NextDocNumberAsync(doc.Kind);
        doc.CreatedById = userId; doc.CreatedAt = DateTime.Now; doc.DocDate = doc.DocDate.Date;
        _db.StockDocuments.Add(doc);
        await _db.SaveChangesAsync();
        foreach (var l in doc.Lines.Where(l => l.Quantity != 0))
        {
            var (kind, sign) = doc.Kind switch
            {
                StockDocKind.Receipt => (StockMoveKind.Receipt, 1),
                StockDocKind.Issue => (StockMoveKind.Issue, -1),
                StockDocKind.Transfer => (StockMoveKind.TransferOut, -1),
                StockDocKind.Return => (StockMoveKind.Return, 1),
                StockDocKind.SupplierReturn => (StockMoveKind.SupplierReturn, -1),
                _ => (StockMoveKind.Adjustment, 1)
            };
            Move(doc.WarehouseId, l.ProductId, sign * l.Quantity, kind, doc.DocDate, doc.Number, userId, docId: doc.Id);
            if (doc.Kind == StockDocKind.Transfer) Move(doc.ToWarehouseId!.Value, l.ProductId, l.Quantity, StockMoveKind.TransferIn, doc.DocDate, doc.Number, userId, docId: doc.Id);
        }
        await _db.SaveChangesAsync();
        return null;
    }

    /// <summary>Hủy phiếu kho: ghi bút toán đảo (không làm tồn âm); giá vốn đã cập nhật khi nhập không đổi lại</summary>
    public async Task<string?> CancelAsync(StockDocument doc, int userId)
    {
        if (doc.IsCancelled) return I18n.T("Phiếu kho đã hủy.");
        var moves = await _db.StockMovements.Where(m => m.StockDocumentId == doc.Id && m.Kind != StockMoveKind.Cancellation).ToListAsync();
        var ids = moves.Select(m => m.ProductId).Distinct().ToList();
        var on = await OnHandAsync(ids);
        var names = await _db.Products.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name);
        var short_ = moves.Where(m => m.Quantity > 0).GroupBy(m => (m.ProductId, m.WarehouseId))
            .Where(g => on.GetValueOrDefault(g.Key) - g.Sum(m => m.Quantity) < 0).Select(g => names[g.Key.ProductId]).ToList();
        if (short_.Count > 0) return I18n.T("Không hủy được: hàng đã xuất bớt, hủy sẽ làm tồn âm ({0}).", string.Join(", ", short_));
        foreach (var m in moves) Move(m.WarehouseId, m.ProductId, -m.Quantity, StockMoveKind.Cancellation, DateTime.Today, I18n.T("Hủy {0}", doc.Number), userId, docId: doc.Id);
        doc.IsCancelled = true; doc.CancelledAt = DateTime.Now;
        await _db.SaveChangesAsync();
        return null;
    }

    public void Move(int warehouseId, int productId, decimal qty, StockMoveKind kind, DateTime date, string? note, int? userId, int? docId = null, int? deliveryId = null) =>
        _db.StockMovements.Add(new StockMovement
        {
            WarehouseId = warehouseId, ProductId = productId, Quantity = qty, Kind = kind, MoveDate = date.Date, Note = note is { Length: > 300 } ? note[..300] : note,
            StockDocumentId = docId, DeliveryId = deliveryId, CreatedById = userId, CreatedAt = DateTime.Now
        });
}

/// <summary>Đơn hàng: lập từ báo giá / hợp đồng, xác nhận (giữ hàng), giao nhiều đợt (xuất kho), lập hoá đơn theo phần đã giao, đóng / hủy</summary>
public class SalesOrderService
{
    private readonly CrmDbContext _db;
    private readonly InventoryService _stock;
    private readonly NotificationService _notify;
    public SalesOrderService(CrmDbContext db, InventoryService stock, NotificationService notify) { _db = db; _stock = stock; _notify = notify; }

    public async Task<string> NextOrderNumberAsync()
    {
        var p = $"DH-{DateTime.Today:yyyy}-";
        var n = await _db.SalesOrders.IgnoreQueryFilters().CountAsync(x => x.Number.StartsWith(p)) + 1;
        string no;
        do no = $"{p}{n++:0000}"; while (await _db.SalesOrders.IgnoreQueryFilters().AnyAsync(x => x.Number == no));
        return no;
    }

    public async Task<string> NextDeliveryNumberAsync()
    {
        var p = $"GH-{DateTime.Today:yyyy}-";
        var n = await _db.Deliveries.CountAsync(x => x.Number.StartsWith(p)) + 1;
        string no;
        do no = $"{p}{n++:0000}"; while (await _db.Deliveries.AnyAsync(x => x.Number == no));
        return no;
    }

    /// <summary>Dòng đơn hàng từ báo giá: đơn giá sau chiết khấu dòng, chiết khấu chung và voucher (giống lập hợp đồng)</summary>
    public static List<SalesLineInput> LinesFromQuote(Quote q)
    {
        var factor = 1 - q.DiscountPercent / 100m;
        if (q.VoucherDiscount > 0 && q.SubTotal - q.DiscountAmount > 0) factor *= 1 - q.VoucherDiscount / (q.SubTotal - q.DiscountAmount);
        return q.Lines.OrderBy(l => l.SortOrder).Select(l => new SalesLineInput
        {
            ProductId = l.ProductId, Description = l.Description, Unit = l.Unit, Quantity = l.Quantity,
            UnitPrice = Math.Round(l.UnitPrice * (1 - l.DiscountPercent / 100m) * factor, 0)
        }).ToList();
    }

    /// <summary>Đánh dấu dòng có quản lý tồn (sản phẩm loại hàng hoá)</summary>
    public async Task MarkStockItemsAsync(SalesOrder o)
    {
        var ids = o.Lines.Where(l => l.ProductId.HasValue).Select(l => l.ProductId!.Value).Distinct().ToList();
        var goods = await _db.Products.Where(p => ids.Contains(p.Id) && p.Type == ProductType.Goods).Select(p => p.Id).ToListAsync();
        foreach (var l in o.Lines) l.IsStockItem = l.ProductId.HasValue && goods.Contains(l.ProductId.Value);
    }

    /// <summary>Xác nhận đơn: bắt đầu giữ hàng. Trả về (lỗi, cảnh báo thiếu hàng)</summary>
    public async Task<(string? Error, string? Warning)> ConfirmAsync(SalesOrder o)
    {
        if (!o.IsEditable) return (I18n.T("Đơn hàng đã xác nhận hoặc đã kết thúc."), null);
        if (o.Lines.Count == 0) return (I18n.T("Đơn hàng cần ít nhất một dòng hàng hoá / dịch vụ."), null);
        await MarkStockItemsAsync(o);
        o.Status = SalesOrderStatus.Confirmed; o.ConfirmedAt = DateTime.Now;
        await _db.SaveChangesAsync();
        return (null, await ShortageAsync(o));
    }

    /// <summary>Cảnh báo thiếu hàng cho đơn (tồn khả dụng toàn công ty sau khi đã giữ cho các đơn)</summary>
    public async Task<string?> ShortageAsync(SalesOrder o)
    {
        var ids = o.Lines.Where(l => l.IsStockItem && l.RemainingToDeliver > 0).Select(l => l.ProductId!.Value).Distinct().ToList();
        if (ids.Count == 0) return null;
        var avail = await _stock.AvailableAsync(ids);
        var names = o.Lines.Where(l => l.ProductId.HasValue).GroupBy(l => l.ProductId!.Value).ToDictionary(g => g.Key, g => g.First().Description);
        var miss = ids.Where(p => avail[p] < 0).Select(p => I18n.T("{0} (thiếu {1})", names[p], (-avail[p]).ToQty())).ToList();
        return miss.Count == 0 ? null : I18n.T("Tồn kho không đủ cho các đơn đang giữ hàng: {0}. Nhập thêm hàng trước khi giao.", string.Join("; ", miss));
    }

    /// <summary>Tính lại số đã giao / đã lập hoá đơn từng dòng và trạng thái giao hàng của đơn</summary>
    public async Task RefreshAsync(int orderId)
    {
        var o = await _db.SalesOrders.IgnoreQueryFilters().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == orderId);
        if (o == null) return;
        var lineIds = o.Lines.Select(l => l.Id).ToList();
        var delivered = await _db.DeliveryLines.Where(l => lineIds.Contains(l.SalesOrderLineId) && (l.Delivery!.Status == DeliveryStatus.Shipped || l.Delivery.Status == DeliveryStatus.Delivered))
            .GroupBy(l => l.SalesOrderLineId).Select(g => new { g.Key, Q = g.Sum(l => l.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Q);
        var invoiced = await _db.InvoiceLines.IgnoreQueryFilters().Where(l => l.SalesOrderLineId != null && lineIds.Contains(l.SalesOrderLineId.Value) && l.Invoice!.Status != InvoiceStatus.Cancelled)
            .GroupBy(l => l.SalesOrderLineId!.Value).Select(g => new { g.Key, Q = g.Sum(l => l.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Q);
        foreach (var l in o.Lines) { l.DeliveredQty = delivered.GetValueOrDefault(l.Id); l.InvoicedQty = invoiced.GetValueOrDefault(l.Id); }
        if (o.IsOpen)
        {
            var stock = o.Lines.Where(l => l.IsStockItem).ToList();
            o.Status = stock.Count > 0 && stock.All(l => l.DeliveredQty >= l.Quantity) ? SalesOrderStatus.Delivered
                : stock.Any(l => l.DeliveredQty > 0) ? SalesOrderStatus.PartiallyDelivered : SalesOrderStatus.Confirmed;
        }
        await _db.SaveChangesAsync();
    }

    /// <summary>Số lượng đã nằm trong phiếu giao chờ xuất kho, theo dòng đơn</summary>
    public async Task<Dictionary<int, decimal>> PendingAsync(int orderId, int? exceptDeliveryId = null) =>
        await _db.DeliveryLines.Where(l => l.Delivery!.SalesOrderId == orderId && l.Delivery.Status == DeliveryStatus.Draft && l.DeliveryId != exceptDeliveryId)
            .GroupBy(l => l.SalesOrderLineId).Select(g => new { g.Key, Q = g.Sum(l => l.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Q);

    /// <summary>Lập phiếu giao (chờ xuất kho) cho phần còn lại của đơn</summary>
    public async Task<(Delivery? Delivery, string? Error)> CreateDeliveryAsync(SalesOrder o, int warehouseId, DateTime planned, IDictionary<int, decimal> qty, string? carrier, string? notes, int userId)
    {
        if (o.Status is not (SalesOrderStatus.Confirmed or SalesOrderStatus.PartiallyDelivered)) return (null, I18n.T("Chỉ giao hàng cho đơn đã xác nhận và chưa giao đủ."));
        if (!await _db.Warehouses.AnyAsync(w => w.Id == warehouseId && w.IsActive)) return (null, I18n.T("Chọn kho."));
        var pending = await PendingAsync(o.Id);
        var d = new Delivery { SalesOrderId = o.Id, WarehouseId = warehouseId, PlannedDate = planned.Date, Carrier = Clip(carrier, 100), Notes = Clip(notes, 500), CreatedById = userId, CreatedAt = DateTime.Now };
        foreach (var l in o.Lines.Where(l => l.IsStockItem))
        {
            var q = Math.Round(qty.TryGetValue(l.Id, out var v) ? v : 0, 2);
            if (q <= 0) continue;
            var room = l.Quantity - l.DeliveredQty - pending.GetValueOrDefault(l.Id);
            if (q > room) return (null, I18n.T("{0}: chỉ còn {1} chưa giao.", l.Description, Math.Max(0, room).ToQty()));
            d.Lines.Add(new DeliveryLine { SalesOrderLineId = l.Id, Quantity = q });
        }
        if (d.Lines.Count == 0) return (null, I18n.T("Nhập số lượng giao cho ít nhất một dòng."));
        d.Number = await NextDeliveryNumberAsync();
        _db.Deliveries.Add(d);
        await _db.SaveChangesAsync();
        return (d, null);
    }

    /// <summary>Xuất kho phiếu giao: trừ tồn (không cho tồn âm), đơn chuyển giao một phần / đã giao đủ</summary>
    public async Task<string?> ShipAsync(Delivery d, int userId)
    {
        if (d.Status != DeliveryStatus.Draft) return I18n.T("Phiếu giao đã xuất kho hoặc đã hủy.");
        var o = await _db.SalesOrders.IgnoreQueryFilters().FirstAsync(x => x.Id == d.SalesOrderId);
        if (o.Status is not (SalesOrderStatus.Confirmed or SalesOrderStatus.PartiallyDelivered)) return I18n.T("Đơn hàng không còn ở trạng thái giao hàng.");
        var lines = await _db.DeliveryLines.Include(l => l.SalesOrderLine).Where(l => l.DeliveryId == d.Id).ToListAsync();
        var need = lines.GroupBy(l => l.SalesOrderLine!.ProductId!.Value).ToDictionary(g => g.Key, g => (Q: g.Sum(l => l.Quantity), Name: g.First().SalesOrderLine!.Description));
        var on = await _stock.OnHandAsync(need.Keys.ToList(), d.WarehouseId);
        var short_ = need.Where(n => on.GetValueOrDefault((n.Key, d.WarehouseId)) < n.Value.Q)
            .Select(n => I18n.T("{0} (tồn {1}, cần {2})", n.Value.Name, on.GetValueOrDefault((n.Key, d.WarehouseId)).ToQty(), n.Value.Q.ToQty())).ToList();
        if (short_.Count > 0) return I18n.T("Không đủ hàng trong kho: {0}", string.Join("; ", short_));
        foreach (var n in need) _stock.Move(d.WarehouseId, n.Key, -n.Value.Q, StockMoveKind.Delivery, DateTime.Today, I18n.T("{0} – đơn {1}", d.Number, o.Number), userId, deliveryId: d.Id);
        d.Status = DeliveryStatus.Shipped; d.ShippedAt = DateTime.Now; d.ShippedById = userId;
        await _db.SaveChangesAsync();
        await RefreshAsync(o.Id);
        return null;
    }

    /// <summary>Khách đã nhận hàng (phiếu chưa xuất kho thì xuất kho luôn); báo người phụ trách đơn</summary>
    public async Task<string?> MarkDeliveredAsync(Delivery d, string? receivedBy, DateTime? at, string? note, int userId)
    {
        if (d.Status == DeliveryStatus.Draft && await ShipAsync(d, userId) is { } err) return err;
        if (d.Status != DeliveryStatus.Shipped) return I18n.T("Phiếu giao đã hoàn tất hoặc đã hủy.");
        d.Status = DeliveryStatus.Delivered; d.DeliveredAt = at ?? DateTime.Now; d.DeliveredById = userId; d.ReceivedBy = Clip(receivedBy, 100);
        if (!string.IsNullOrWhiteSpace(note)) d.Notes = Clip(string.IsNullOrEmpty(d.Notes) ? note.Trim() : d.Notes + " · " + note.Trim(), 500);
        var o = await _db.SalesOrders.IgnoreQueryFilters().Include(x => x.Customer).FirstAsync(x => x.Id == d.SalesOrderId);
        if (o.OwnerId != userId)
            _notify.Add(o.OwnerId, "order", I18n.T("Đã giao hàng {0} cho {1} (đơn {2})", d.Number, o.Customer?.Name ?? "", o.Number), $"/Deliveries/Details/{d.Id}", userId);
        await _db.SaveChangesAsync();
        return null;
    }

    /// <summary>Hủy phiếu giao: phiếu đã xuất kho thì nhập lại kho; phiếu khách đã nhận thì xử lý hàng trả qua khiếu nại / đổi trả</summary>
    public async Task<string?> CancelDeliveryAsync(Delivery d, int userId)
    {
        if (d.Status == DeliveryStatus.Cancelled) return I18n.T("Phiếu giao đã hủy.");
        if (d.Status == DeliveryStatus.Delivered) return I18n.T("Khách đã nhận hàng – xử lý hàng trả qua Khiếu nại & đổi trả và phiếu nhập kho.");
        if (d.Status == DeliveryStatus.Shipped)
            foreach (var m in await _db.StockMovements.Where(m => m.DeliveryId == d.Id && m.Kind == StockMoveKind.Delivery).ToListAsync())
                _stock.Move(m.WarehouseId, m.ProductId, -m.Quantity, StockMoveKind.DeliveryReversal, DateTime.Today, I18n.T("Hủy {0}", d.Number), userId, deliveryId: d.Id);
        d.Status = DeliveryStatus.Cancelled;
        await _db.SaveChangesAsync();
        await RefreshAsync(d.SalesOrderId);
        return null;
    }

    /// <summary>Hủy đơn: chưa xuất kho lần nào và chưa có hoá đơn</summary>
    public async Task<string?> CancelOrderAsync(SalesOrder o, string? reason)
    {
        if (o.Status is SalesOrderStatus.Cancelled or SalesOrderStatus.Closed) return I18n.T("Đơn hàng đã kết thúc.");
        if (await _db.Deliveries.AnyAsync(d => d.SalesOrderId == o.Id && (d.Status == DeliveryStatus.Shipped || d.Status == DeliveryStatus.Delivered)))
            return I18n.T("Đơn đã xuất kho – hủy các phiếu giao trước, hoặc Đóng đơn để ngừng giao phần còn lại.");
        if (await _db.Invoices.IgnoreQueryFilters().AnyAsync(i => i.SalesOrderId == o.Id && i.Status != InvoiceStatus.Cancelled))
            return I18n.T("Đơn đã có hoá đơn – hủy / xoá hoá đơn trước.");
        await DropDraftDeliveriesAsync(o.Id);
        o.Status = SalesOrderStatus.Cancelled; o.ClosedAt = DateTime.Now; o.CancelReason = Clip(reason, 500);
        await _db.SaveChangesAsync();
        return null;
    }

    /// <summary>Đóng đơn: ngừng giao phần còn lại (bỏ giữ hàng), giữ nguyên phần đã giao / đã lập hoá đơn</summary>
    public async Task<string?> CloseAsync(SalesOrder o, string? reason)
    {
        if (!o.IsOpen) return I18n.T("Chỉ đóng đơn hàng đang thực hiện.");
        await DropDraftDeliveriesAsync(o.Id);
        o.Status = SalesOrderStatus.Closed; o.ClosedAt = DateTime.Now; o.CancelReason = Clip(reason, 500);
        await _db.SaveChangesAsync();
        return null;
    }

    private async Task DropDraftDeliveriesAsync(int orderId)
    {
        foreach (var d in await _db.Deliveries.Where(d => d.SalesOrderId == orderId && d.Status == DeliveryStatus.Draft).ToListAsync()) d.Status = DeliveryStatus.Cancelled;
    }

    /// <summary>Dòng hoá đơn gợi ý: hàng hoá theo phần đã giao chưa lập hoá đơn, dịch vụ theo phần chưa lập hoá đơn</summary>
    public static List<SalesLineInput> InvoiceLines(SalesOrder o) =>
        o.Lines.OrderBy(l => l.SortOrder)
            .Select(l => (l, q: (l.IsStockItem ? l.DeliveredQty : l.Quantity) - l.InvoicedQty))
            .Where(x => x.q > 0)
            .Select(x => new SalesLineInput { ProductId = x.l.ProductId, Description = x.l.Description, Unit = x.l.Unit, Quantity = x.q, UnitPrice = x.l.UnitPrice, SalesOrderLineId = x.l.Id })
            .ToList();

    /// <summary>Kiểm tra dòng hoá đơn gắn đơn hàng: đúng đơn, không vượt số lượng đặt (tính cả hoá đơn khác chưa hủy). Trả về lỗi hoặc null</summary>
    public async Task<string?> ValidateInvoiceAsync(int salesOrderId, int? invoiceId, IEnumerable<SalesLineInput> lines)
    {
        var order = await _db.SalesOrders.IgnoreQueryFilters().Include(o => o.Lines).AsNoTracking().FirstOrDefaultAsync(o => o.Id == salesOrderId);
        if (order == null) return I18n.T("Không tìm thấy đơn hàng.");
        if (order.Status is SalesOrderStatus.Draft or SalesOrderStatus.Cancelled) return I18n.T("Chỉ lập hoá đơn cho đơn hàng đã xác nhận.");
        var byLine = order.Lines.ToDictionary(l => l.Id);
        var ids = byLine.Keys.ToList();
        var other = await _db.InvoiceLines.IgnoreQueryFilters().Where(l => l.SalesOrderLineId != null && ids.Contains(l.SalesOrderLineId.Value) && l.InvoiceId != invoiceId && l.Invoice!.Status != InvoiceStatus.Cancelled)
            .GroupBy(l => l.SalesOrderLineId!.Value).Select(g => new { g.Key, Q = g.Sum(l => l.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Q);
        foreach (var g in lines.Where(l => l.SalesOrderLineId.HasValue).GroupBy(l => l.SalesOrderLineId!.Value))
        {
            if (!byLine.TryGetValue(g.Key, out var ol)) return I18n.T("Dòng hoá đơn không thuộc đơn hàng {0}.", order.Number);
            var room = ol.Quantity - other.GetValueOrDefault(g.Key);
            if (g.Sum(l => l.Quantity) > room) return I18n.T("{0}: chỉ còn {1} chưa lập hoá đơn theo đơn {2}.", ol.Description, Math.Max(0, room).ToQty(), order.Number);
        }
        return null;
    }

    private static string? Clip(string? s, int n) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length <= n ? s.Trim() : s.Trim()[..n];
}

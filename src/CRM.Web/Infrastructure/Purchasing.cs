using CRM.Web.Data;
using CRM.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Infrastructure;

/// <summary>Công nợ phải trả một nhà cung cấp: giá trị hàng đã nhận (gồm VAT) − đã trả; quá hạn theo hạn thanh toán của nhà cung cấp</summary>
public record PayableRow(int SupplierId, string Code, string Name, int TermDays, decimal Received, decimal Paid, decimal Overdue, DateTime? OldestDue, decimal Returned = 0)
{
    /// <summary>Còn phải trả = hàng đã nhận − hàng đã trả lại nhà cung cấp − đã trả tiền (nhà cung cấp hoàn tiền là phiếu chi âm)</summary>
    public decimal Balance => Received - Returned - Paid;
}

/// <summary>Dòng hàng trả nhà cung cấp nhập từ form</summary>
public record SupplierReturnLine(int ProductId, decimal Quantity, decimal? UnitCost);

/// <summary>Gợi ý đặt hàng: hàng có tồn tối thiểu mà (khả dụng + đang về) thấp hơn mức đó</summary>
public record ReorderRow(int ProductId, string Code, string Name, string Unit, decimal Available, decimal OnOrder, decimal MinStock, decimal Suggested, int? LastSupplierId, string? LastSupplier, decimal LastPrice);

/// <summary>Mua hàng: đơn mua (duyệt theo ApprovalKind.Purchase) → nhận hàng nhiều đợt (phiếu nhập kho, giá vốn = giá mua) → trả tiền nhà cung cấp</summary>
public class PurchaseService
{
    private readonly CrmDbContext _db;
    private readonly InventoryService _stock;
    private readonly ApprovalService _approvals;
    private readonly NotificationService _notify;
    public PurchaseService(CrmDbContext db, InventoryService stock, ApprovalService approvals, NotificationService notify) { _db = db; _stock = stock; _approvals = approvals; _notify = notify; }

    public async Task<string> NextOrderNumberAsync()
    {
        var p = $"MH-{DateTime.Today:yyyy}-";
        var n = await _db.PurchaseOrders.CountAsync(x => x.Number.StartsWith(p)) + 1;
        string no;
        do no = $"{p}{n++:0000}"; while (await _db.PurchaseOrders.AnyAsync(x => x.Number == no));
        return no;
    }

    public async Task<string> NextPaymentNumberAsync()
    {
        var p = $"CNCC-{DateTime.Today:yyyy}-";
        var n = await _db.SupplierPayments.CountAsync(x => x.Number.StartsWith(p)) + 1;
        string no;
        do no = $"{p}{n++:0000}"; while (await _db.SupplierPayments.AnyAsync(x => x.Number == no));
        return no;
    }

    /// <summary>Kiểm tra dòng đơn mua: phải là hàng hoá, số lượng &gt; 0. Trả về lỗi hoặc null</summary>
    public async Task<string?> ValidateLinesAsync(IEnumerable<PurchaseOrderLine> lines)
    {
        var list = lines.ToList();
        if (list.Count == 0) return I18n.T("Đơn mua cần ít nhất một dòng hàng hoá.");
        var ids = list.Select(l => l.ProductId).Distinct().ToList();
        var goods = await _db.Products.Where(p => ids.Contains(p.Id) && p.Type == ProductType.Goods).CountAsync();
        if (goods != ids.Count) return I18n.T("Đơn mua chỉ gồm hàng hoá có trong danh mục (chọn sản phẩm cho mọi dòng).");
        if (list.Any(l => l.Quantity <= 0 || l.UnitPrice < 0)) return I18n.T("Số lượng / đơn giá không hợp lệ.");
        return null;
    }

    /// <summary>Gửi đơn: theo chính sách duyệt mua hàng; không có cấp nào phù hợp thì chuyển Đã đặt hàng ngay</summary>
    public async Task<string?> SubmitAsync(PurchaseOrder po, int userId)
    {
        if (!po.IsEditable) return I18n.T("Đơn mua đã gửi hoặc đã xử lý.");
        if (await ValidateLinesAsync(po.Lines) is { } err) return err;
        var policy = await _approvals.PolicyAsync();
        if (policy.LevelsFor(ApprovalKind.Purchase, po.Total).Count == 0)
        {
            po.Status = PurchaseStatus.Ordered; po.OrderedAt = DateTime.Now; po.RejectReason = null;
            await _db.SaveChangesAsync();
            return null;
        }
        po.Status = PurchaseStatus.Pending; po.RejectReason = null;
        await _db.SaveChangesAsync();
        var branch = await _db.Users.Where(u => u.Id == (po.OwnerId ?? userId)).Select(u => u.BranchId).FirstOrDefaultAsync();
        var supplier = await _db.Suppliers.Where(s => s.Id == po.SupplierId).Select(s => s.Name).FirstOrDefaultAsync();
        var (_, aerr) = await _approvals.SubmitAsync(ApprovalKind.Purchase, nameof(PurchaseOrder), po.Id, I18n.T("Đơn mua {0} – {1}", po.Number, supplier ?? ""), po.Total, po.Total, branch, po.Notes, userId);
        if (aerr != null) { po.Status = PurchaseStatus.Draft; await _db.SaveChangesAsync(); }
        return aerr;
    }

    /// <summary>Nhận hàng theo đơn: lập phiếu nhập kho (đơn giá = giá mua, cập nhật giá vốn bình quân), cập nhật số đã nhận</summary>
    public async Task<(StockDocument? Doc, string? Error)> ReceiveAsync(PurchaseOrder po, int warehouseId, DateTime date, IDictionary<int, decimal> qty, string? supplierInvoiceNo, string? notes, int userId)
    {
        if (!po.IsOpen) return (null, I18n.T("Chỉ nhận hàng cho đơn đã đặt và chưa nhận đủ."));
        var supplier = await _db.Suppliers.Where(s => s.Id == po.SupplierId).Select(s => s.Name).FirstAsync();
        var doc = new StockDocument { Kind = StockDocKind.Receipt, WarehouseId = warehouseId, DocDate = date, Partner = supplier, PurchaseOrderId = po.Id,
            Notes = Clip(string.Join(" · ", new[] { I18n.T("Nhận hàng đơn mua {0}", po.Number), string.IsNullOrWhiteSpace(supplierInvoiceNo) ? null : I18n.T("HĐ NCC {0}", supplierInvoiceNo.Trim()), notes?.Trim() }.Where(x => !string.IsNullOrEmpty(x))), 500) };
        foreach (var l in po.Lines)
        {
            var q = Math.Round(qty.TryGetValue(l.Id, out var v) ? v : 0, 2);
            if (q <= 0) continue;
            if (q > l.Remaining) return (null, I18n.T("{0}: chỉ còn {1} chưa nhận.", l.Description, l.Remaining.ToQty()));
            doc.Lines.Add(new StockDocumentLine { ProductId = l.ProductId, Quantity = q, UnitCost = l.UnitPrice, PurchaseOrderLineId = l.Id });
        }
        if (doc.Lines.Count == 0) return (null, I18n.T("Nhập số lượng nhận cho ít nhất một dòng."));
        if (await _stock.PostAsync(doc, userId) is { } err) return (null, err);
        if (!string.IsNullOrWhiteSpace(supplierInvoiceNo) && string.IsNullOrEmpty(po.SupplierInvoiceNo)) po.SupplierInvoiceNo = Clip(supplierInvoiceNo, 50);
        await _db.SaveChangesAsync();
        await RefreshAsync(po.Id);
        if (po.OwnerId.HasValue && po.OwnerId != userId)
            _notify.Add(po.OwnerId, "order", I18n.T("Đã nhận hàng đơn mua {0} ({1})", po.Number, doc.Number), $"/Purchases/Details/{po.Id}", userId);
        await _db.SaveChangesAsync();
        return (doc, null);
    }

    /// <summary>Tính lại số đã nhận từng dòng (phiếu nhập chưa hủy) và trạng thái nhận hàng</summary>
    public async Task RefreshAsync(int purchaseOrderId)
    {
        var po = await _db.PurchaseOrders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == purchaseOrderId);
        if (po == null) return;
        var ids = po.Lines.Select(l => l.Id).ToList();
        var got = await _db.StockDocumentLines.Where(l => l.PurchaseOrderLineId != null && ids.Contains(l.PurchaseOrderLineId.Value) && !l.StockDocument!.IsCancelled)
            .GroupBy(l => l.PurchaseOrderLineId!.Value).Select(g => new { g.Key, Q = g.Sum(l => l.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Q);
        foreach (var l in po.Lines) l.ReceivedQty = got.GetValueOrDefault(l.Id);
        if (po.Status is PurchaseStatus.Ordered or PurchaseStatus.PartiallyReceived or PurchaseStatus.Received)
            po.Status = po.Lines.All(l => l.ReceivedQty >= l.Quantity) ? PurchaseStatus.Received
                : po.Lines.Any(l => l.ReceivedQty > 0) ? PurchaseStatus.PartiallyReceived : PurchaseStatus.Ordered;
        await _db.SaveChangesAsync();
    }

    /// <summary>Hủy đơn mua: chưa nhận hàng (phiếu nhập chưa hủy) và chưa trả tiền; đơn đang chờ duyệt thì rút đề nghị</summary>
    public async Task<string?> CancelAsync(PurchaseOrder po, string? reason)
    {
        if (po.Status is PurchaseStatus.Cancelled or PurchaseStatus.Closed) return I18n.T("Đơn mua đã kết thúc.");
        if (await _db.StockDocuments.AnyAsync(d => d.PurchaseOrderId == po.Id && !d.IsCancelled)) return I18n.T("Đơn đã nhận hàng – hủy phiếu nhập trước, hoặc Đóng đơn để ngừng nhận phần còn lại.");
        if (await _db.SupplierPayments.AnyAsync(p => p.PurchaseOrderId == po.Id)) return I18n.T("Đơn đã có phiếu chi trả nhà cung cấp.");
        if (po.Status == PurchaseStatus.Pending)
            foreach (var r in await _db.ApprovalRequests.Include(x => x.Steps).Where(r => r.Kind == ApprovalKind.Purchase && r.EntityType == nameof(PurchaseOrder) && r.EntityId == po.Id && r.Status == ApprovalStatus.Pending).ToListAsync())
            { r.Status = ApprovalStatus.Cancelled; r.DecidedAt = DateTime.Now; foreach (var s in r.Steps.Where(s => s.Status == ApprovalStepStatus.Pending || s.Status == ApprovalStepStatus.Waiting)) s.Status = ApprovalStepStatus.Skipped; }
        po.Status = PurchaseStatus.Cancelled; po.ClosedAt = DateTime.Now; po.RejectReason = Clip(reason, 500);
        await _db.SaveChangesAsync();
        return null;
    }

    /// <summary>Đóng đơn: ngừng nhận phần còn lại (không tính vào hàng đang về)</summary>
    public async Task<string?> CloseAsync(PurchaseOrder po, string? reason)
    {
        if (!po.IsOpen) return I18n.T("Chỉ đóng đơn mua đang chờ hàng.");
        po.Status = PurchaseStatus.Closed; po.ClosedAt = DateTime.Now; po.RejectReason = Clip(reason, 500);
        await _db.SaveChangesAsync();
        return null;
    }

    /// <summary>Đã trả theo đơn mua</summary>
    public Task<decimal> PaidAsync(int purchaseOrderId) =>
        _db.SupplierPayments.Where(p => p.PurchaseOrderId == purchaseOrderId).SumAsync(p => (decimal?)p.Amount).ContinueWith(t => t.Result ?? 0);

    /// <summary>Ghi phiếu chi trả nhà cung cấp; theo đơn thì không vượt tổng giá trị đơn (cho trả trước khi hàng về)</summary>
    public async Task<(SupplierPayment? Payment, string? Error)> PayAsync(int supplierId, int? purchaseOrderId, decimal amount, DateTime date, string? method, string? reference, string? notes, int userId)
    {
        amount = Math.Round(amount, 0);
        if (amount <= 0) return (null, I18n.T("Số tiền phải lớn hơn 0."));
        if (date.Date > DateTime.Today) return (null, I18n.T("Ngày chi không được ở tương lai."));
        if (!await _db.Suppliers.AnyAsync(s => s.Id == supplierId)) return (null, I18n.T("Không tìm thấy nhà cung cấp."));
        if (purchaseOrderId.HasValue)
        {
            var po = await _db.PurchaseOrders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == purchaseOrderId && x.SupplierId == supplierId);
            if (po == null || po.Status is PurchaseStatus.Draft or PurchaseStatus.Pending or PurchaseStatus.Cancelled) return (null, I18n.T("Chỉ trả tiền cho đơn mua đã đặt hàng."));
            var paid = await PaidAsync(po.Id);
            if (paid + amount > po.Total) return (null, I18n.T("Vượt giá trị đơn mua: đã trả {0} / {1} đ.", paid.ToMoney(), po.Total.ToMoney()));
        }
        var p = new SupplierPayment { Number = await NextPaymentNumberAsync(), SupplierId = supplierId, PurchaseOrderId = purchaseOrderId, PaymentDate = date.Date, Amount = amount,
            Method = Clip(method, 100), Reference = Clip(reference, 100), Notes = Clip(notes, 500), CreatedById = userId, CreatedAt = DateTime.Now };
        _db.SupplierPayments.Add(p);
        await _db.SaveChangesAsync();
        return (p, null);
    }

    /// <summary>Công nợ phải trả theo nhà cung cấp (chỉ nhà cung cấp có phát sinh)</summary>
    public async Task<List<PayableRow>> PayablesAsync()
    {
        var pos = await _db.PurchaseOrders.AsNoTracking().Include(p => p.Lines).Where(p => p.Status != PurchaseStatus.Draft && p.Status != PurchaseStatus.Pending && p.Status != PurchaseStatus.Cancelled).ToListAsync();
        var paidByPo = await _db.SupplierPayments.Where(p => p.PurchaseOrderId != null).GroupBy(p => p.PurchaseOrderId!.Value).Select(g => new { g.Key, A = g.Sum(p => p.Amount) }).ToDictionaryAsync(x => x.Key, x => x.A);
        var paidBySupplier = await _db.SupplierPayments.GroupBy(p => p.SupplierId).Select(g => new { g.Key, A = g.Sum(p => p.Amount) }).ToDictionaryAsync(x => x.Key, x => x.A);
        var poIds = pos.Select(p => p.Id).ToList();
        var lastReceipt = await _db.StockDocuments.Where(d => d.PurchaseOrderId != null && poIds.Contains(d.PurchaseOrderId.Value) && !d.IsCancelled)
            .GroupBy(d => d.PurchaseOrderId!.Value).Select(g => new { g.Key, D = g.Max(d => d.DocDate) }).ToDictionaryAsync(x => x.Key, x => x.D);
        var returns = await _db.StockDocuments.AsNoTracking().Where(d => d.Kind == StockDocKind.SupplierReturn && !d.IsCancelled && d.SupplierId != null)
            .Select(d => new { SupplierId = d.SupplierId!.Value, d.PurchaseOrderId, V = d.ReturnValue ?? 0 }).ToListAsync();
        var returnedByPo = returns.Where(r => r.PurchaseOrderId != null).GroupBy(r => r.PurchaseOrderId!.Value).ToDictionary(g => g.Key, g => g.Sum(r => r.V));
        var returnedBySupplier = returns.GroupBy(r => r.SupplierId).ToDictionary(g => g.Key, g => g.Sum(r => r.V));
        var suppliers = await _db.Suppliers.AsNoTracking().ToDictionaryAsync(s => s.Id);
        var ids = pos.Select(p => p.SupplierId).Concat(paidBySupplier.Keys).Concat(returnedBySupplier.Keys).Distinct();
        var today = DateTime.Today;
        return ids.Where(suppliers.ContainsKey).Select(sid =>
        {
            var s = suppliers[sid];
            decimal overdue = 0; DateTime? oldest = null;
            foreach (var po in pos.Where(p => p.SupplierId == sid))
            {
                var open = po.ReceivedValue - paidByPo.GetValueOrDefault(po.Id) - returnedByPo.GetValueOrDefault(po.Id);
                if (open <= 0 || !lastReceipt.TryGetValue(po.Id, out var d)) continue;
                var due = d.AddDays(s.PaymentTermDays);
                if (oldest == null || due < oldest) oldest = due;
                if (due < today) overdue += open;
            }
            return new PayableRow(sid, s.Code, s.Name, s.PaymentTermDays, pos.Where(p => p.SupplierId == sid).Sum(p => p.ReceivedValue), paidBySupplier.GetValueOrDefault(sid), overdue, oldest,
                returnedBySupplier.GetValueOrDefault(sid));
        }).Where(r => r.Received != 0 || r.Paid != 0 || r.Returned != 0).OrderByDescending(r => r.Overdue).ThenByDescending(r => r.Balance).ToList();
    }

    /// <summary>Đã trả lại nhà cung cấp theo dòng đơn mua (phiếu trả chưa hủy)</summary>
    public async Task<Dictionary<int, decimal>> ReturnedToSupplierAsync(int purchaseOrderId) =>
        await _db.StockDocumentLines.Where(l => l.PurchaseOrderLineId != null && l.StockDocument!.PurchaseOrderId == purchaseOrderId && l.StockDocument.Kind == StockDocKind.SupplierReturn && !l.StockDocument.IsCancelled)
            .GroupBy(l => l.PurchaseOrderLineId!.Value).Select(g => new { g.Key, Q = g.Sum(l => l.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Q);

    /// <summary>
    /// Trả hàng cho nhà cung cấp: phiếu xuất kho loại Trả hàng NCC, giảm công nợ phải trả theo giá trị hàng trả (gồm VAT).
    /// Theo đơn mua thì giá trả mặc định = giá mua, VAT theo đơn, không trả vượt số đã nhận; không theo đơn thì giá mặc định = giá vốn.
    /// </summary>
    public async Task<(StockDocument? Doc, string? Error)> SupplierReturnAsync(int supplierId, int? purchaseOrderId, int warehouseId, DateTime date, decimal vatPercent,
        IEnumerable<SupplierReturnLine> input, string? notes, int userId)
    {
        var supplier = await _db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == supplierId);
        if (supplier == null) return (null, I18n.T("Chọn nhà cung cấp."));
        var lines = input.Where(l => l.ProductId > 0 && l.Quantity > 0).ToList();
        if (lines.Count == 0) return (null, I18n.T("Phiếu kho cần ít nhất một dòng hàng."));
        PurchaseOrder? po = null;
        Dictionary<int, decimal> already = new();
        if (purchaseOrderId.HasValue)
        {
            po = await _db.PurchaseOrders.Include(p => p.Lines).AsNoTracking().FirstOrDefaultAsync(p => p.Id == purchaseOrderId);
            if (po == null || po.SupplierId != supplierId) return (null, I18n.T("Đơn mua không thuộc nhà cung cấp đã chọn."));
            already = await ReturnedToSupplierAsync(po.Id);
            vatPercent = po.VatPercent;
        }
        var costs = await _db.Products.Where(p => lines.Select(l => l.ProductId).Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.CostPrice);
        var doc = new StockDocument
        {
            Kind = StockDocKind.SupplierReturn, WarehouseId = warehouseId, DocDate = date, Partner = supplier.Name, SupplierId = supplierId, PurchaseOrderId = po?.Id,
            Notes = Clip(string.Join(" · ", new[] { po != null ? I18n.T("Trả hàng theo đơn mua {0}", po.Number) : I18n.T("Trả hàng nhà cung cấp"), notes?.Trim() }.Where(x => !string.IsNullOrEmpty(x))), 500)
        };
        decimal value = 0;
        foreach (var g in lines.GroupBy(l => l.ProductId))
        {
            var qty = Math.Round(g.Sum(l => l.Quantity), 2);
            var price = g.First().UnitCost;
            int? poLineId = null;
            if (po != null)
            {
                var pl = po.Lines.FirstOrDefault(l => l.ProductId == g.Key);
                if (pl == null) return (null, I18n.T("Mặt hàng không có trong đơn mua {0}.", po.Number));
                var room = pl.ReceivedQty - already.GetValueOrDefault(pl.Id);
                if (qty > room) return (null, I18n.T("{0}: chỉ còn {1} đã nhận chưa trả lại.", pl.Description, Math.Max(0, room).ToQty()));
                poLineId = pl.Id; price ??= pl.UnitPrice;
            }
            price = Math.Round(price ?? costs.GetValueOrDefault(g.Key), 0);
            if (price < 0) return (null, I18n.T("Số lượng / đơn giá không hợp lệ."));
            doc.Lines.Add(new StockDocumentLine { ProductId = g.Key, Quantity = qty, UnitCost = price, PurchaseOrderLineId = poLineId });
            value += qty * price.Value;
        }
        doc.ReturnValue = Math.Round(value * (1 + Math.Clamp(vatPercent, 0, 100) / 100m), 0);
        return await _stock.PostAsync(doc, userId) is { } err ? (null, err) : (doc, null);
    }

    /// <summary>Nhà cung cấp hoàn tiền (sau khi trả hàng / trả thừa): ghi phiếu chi âm</summary>
    public async Task<(SupplierPayment? Payment, string? Error)> SupplierRefundAsync(int supplierId, decimal amount, DateTime date, string? method, string? reference, string? notes, int userId)
    {
        amount = Math.Round(amount, 0);
        if (amount <= 0) return (null, I18n.T("Số tiền phải lớn hơn 0."));
        if (date.Date > DateTime.Today) return (null, I18n.T("Ngày chi không được ở tương lai."));
        if (!await _db.Suppliers.AnyAsync(s => s.Id == supplierId)) return (null, I18n.T("Không tìm thấy nhà cung cấp."));
        var p = new SupplierPayment { Number = await NextPaymentNumberAsync(), SupplierId = supplierId, PaymentDate = date.Date, Amount = -amount, Method = Clip(method, 100), Reference = Clip(reference, 100),
            Notes = Clip(string.IsNullOrWhiteSpace(notes) ? I18n.T("Nhà cung cấp hoàn tiền") : I18n.T("Nhà cung cấp hoàn tiền") + " · " + notes.Trim(), 500), CreatedById = userId, CreatedAt = DateTime.Now };
        _db.SupplierPayments.Add(p);
        await _db.SaveChangesAsync();
        return (p, null);
    }

    /// <summary>Hàng đang về: phần chưa nhận của đơn mua đã đặt, theo sản phẩm</summary>
    public async Task<Dictionary<int, decimal>> OnOrderAsync(ICollection<int>? productIds = null)
    {
        var q = _db.PurchaseOrderLines.Where(l => l.Quantity > l.ReceivedQty && (l.PurchaseOrder!.Status == PurchaseStatus.Ordered || l.PurchaseOrder.Status == PurchaseStatus.PartiallyReceived));
        if (productIds != null) q = q.Where(l => productIds.Contains(l.ProductId));
        return await q.GroupBy(l => l.ProductId).Select(g => new { g.Key, Q = g.Sum(l => l.Quantity - l.ReceivedQty) }).ToDictionaryAsync(x => x.Key, x => x.Q);
    }

    /// <summary>Gợi ý đặt hàng: hàng hoá đang kinh doanh có tồn tối thiểu, (khả dụng + đang về) dưới mức → đề xuất đặt bù cho đủ tồn tối thiểu</summary>
    public async Task<List<ReorderRow>> ReorderAsync()
    {
        var products = await _db.Products.AsNoTracking().Where(p => p.Type == ProductType.Goods && p.IsActive && p.MinStock != null && p.MinStock > 0)
            .Select(p => new { p.Id, p.Code, p.Name, p.Unit, Min = p.MinStock!.Value, p.CostPrice }).ToListAsync();
        if (products.Count == 0) return new();
        var ids = products.Select(p => p.Id).ToList();
        var avail = await _stock.AvailableAsync(ids);
        var onOrder = await OnOrderAsync(ids);
        var last = (await _db.PurchaseOrderLines.AsNoTracking().Where(l => ids.Contains(l.ProductId) && l.PurchaseOrder!.Status != PurchaseStatus.Cancelled && l.PurchaseOrder.Status != PurchaseStatus.Draft)
                .Select(l => new { l.ProductId, l.PurchaseOrder!.SupplierId, Supplier = l.PurchaseOrder.Supplier!.Name, l.UnitPrice, l.PurchaseOrder.OrderDate, l.PurchaseOrderId }).ToListAsync())
            .GroupBy(x => x.ProductId).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.PurchaseOrderId).First());
        return products.Select(p =>
            {
                var projected = avail.GetValueOrDefault(p.Id) + onOrder.GetValueOrDefault(p.Id);
                var l = last.GetValueOrDefault(p.Id);
                return new ReorderRow(p.Id, p.Code, p.Name, p.Unit, avail.GetValueOrDefault(p.Id), onOrder.GetValueOrDefault(p.Id), p.Min, Math.Ceiling(p.Min - projected),
                    l?.SupplierId, l?.Supplier, l?.UnitPrice ?? p.CostPrice);
            })
            .Where(r => r.Suggested > 0).OrderBy(r => r.LastSupplier ?? "~").ThenBy(r => r.Name).ToList();
    }

    private static string? Clip(string? s, int n) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length <= n ? s.Trim() : s.Trim()[..n];
}

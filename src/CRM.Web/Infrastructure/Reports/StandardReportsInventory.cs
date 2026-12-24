using CRM.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;
using static CRM.Web.Infrastructure.I18n;
using K = CRM.Web.Infrastructure.Reports.ReportColumnKind;

namespace CRM.Web.Infrastructure.Reports;

/// <summary>
/// Báo cáo kho, mua hàng và lãi gộp: nhập – xuất – tồn, hàng chậm luân chuyển, lãi gộp theo hàng hoá / nhóm hàng / nhân viên, mua hàng theo nhà cung cấp.
/// Lãi gộp = doanh thu hoá đơn đã phát hành (trước thuế, sau voucher) − giá vốn (chốt lúc phát hành; hoá đơn cũ dùng giá vốn hiện tại).
/// </summary>
public static partial class StandardReports
{
    public static string GroupInventory => T("Kho & mua hàng");
    private const string CostPermission = "Field.Cost";

    private static IReadOnlyList<ReportDefinition> InventoryReports => new ReportDefinition[]
    {
        new("stock-movement", GroupInventory, T("Nhập – xuất – tồn theo kỳ"), T("Mỗi mặt hàng: tồn đầu kỳ, nhập mua, nhập hàng trả, xuất giao hàng, xuất khác, trả nhà cung cấp, chênh lệch kiểm kê và tồn cuối kỳ (cộng mọi kho, không tính chuyển kho nội bộ)."), "box",
            ReportFilters.Period, StockMovementReport, "Inventory.View"),
        new("stock-slow", GroupInventory, T("Hàng chậm luân chuyển"), T("Hàng còn tồn xếp theo số ngày không xuất bán: giá trị tồn (giá vốn), lượng bán trong kỳ, số ngày tồn đủ bán – để xả hàng / dừng nhập."), "clock",
            ReportFilters.Period | ReportFilters.Top, SlowMovingReport, CostPermission),
        new("gross-margin-product", GroupInventory, T("Lãi gộp theo hàng hoá"), T("Hoá đơn phát hành trong kỳ: số lượng, doanh thu (trước thuế, sau voucher), giá vốn, lãi gộp và tỷ suất lãi gộp từng hàng hoá / dịch vụ."), "trending",
            ReportFilters.Period | ReportFilters.Owner | ReportFilters.Top, MarginByProduct, CostPermission),
        new("gross-margin-category", GroupInventory, T("Lãi gộp theo nhóm hàng"), T("Doanh thu, giá vốn, lãi gộp và tỷ trọng lãi gộp theo nhóm sản phẩm trên hoá đơn phát hành trong kỳ."), "category",
            ReportFilters.Period | ReportFilters.Owner, MarginByCategory, CostPermission),
        new("gross-margin-rep", GroupInventory, T("Lãi gộp theo nhân viên"), T("Doanh thu, giá vốn, lãi gộp trên hoá đơn từng nhân viên phụ trách, trừ chi phí bán hàng đã duyệt trong kỳ ra lãi sau chi phí."), "users",
            ReportFilters.Period, MarginByRep, CostPermission),
        new("purchases-by-supplier", GroupInventory, T("Mua hàng theo nhà cung cấp"), T("Đơn mua đặt trong kỳ: số đơn, giá trị đặt, giá trị đã nhận, hàng trả lại, tiền đã trả, đơn đang trễ và tỷ lệ giao đúng hẹn của từng nhà cung cấp."), "cart",
            ReportFilters.Period, PurchasesBySupplier, "Purchasing.View"),
    };

    private sealed record MarginLine(int? ProductId, string Code, string Name, string? Category, int? OwnerId, decimal Quantity, decimal Revenue, decimal Cost);

    /// <summary>Dòng hoá đơn đã phát hành trong kỳ: doanh thu sau voucher (phân bổ theo tỷ lệ), giá vốn chốt (hoặc giá vốn hiện tại)</summary>
    private static async Task<List<MarginLine>> MarginLinesAsync(ReportContext x)
    {
        var f = x.Filter; var owner = x.Owner;
        var invoices = await x.Db.Invoices.AsNoTracking()
            .Where(i => (i.Status == InvoiceStatus.Issued || i.Status == InvoiceStatus.PartiallyPaid || i.Status == InvoiceStatus.Paid)
                && i.InvoiceDate >= f.FromDate && i.InvoiceDate < f.ToExclusive && (owner == null || i.OwnerId == owner))
            .Select(i => new { i.Id, i.OwnerId, i.SubTotal, i.VoucherDiscount }).ToListAsync();
        var ids = invoices.Select(i => i.Id).ToList();
        var byId = invoices.ToDictionary(i => i.Id);
        var lines = await x.Db.InvoiceLines.AsNoTracking().Where(l => ids.Contains(l.InvoiceId))
            .Select(l => new { l.InvoiceId, l.ProductId, l.Description, l.Quantity, l.LineTotal, l.UnitCost, Code = l.Product != null ? l.Product.Code : "", Name = l.Product != null ? l.Product.Name : null,
                Category = l.Product != null ? l.Product.Category : null, Cost = l.Product != null ? l.Product.CostPrice : 0 }).ToListAsync();
        return lines.Select(l =>
        {
            var inv = byId[l.InvoiceId];
            var factor = inv.SubTotal > 0 && inv.VoucherDiscount > 0 ? 1 - inv.VoucherDiscount / inv.SubTotal : 1;
            return new MarginLine(l.ProductId, l.Code, l.Name ?? l.Description, l.ProductId == null ? null : l.Category, inv.OwnerId, l.Quantity,
                Math.Round(l.LineTotal * factor, 0), l.ProductId == null ? 0 : Math.Round(l.Quantity * (l.UnitCost ?? l.Cost), 0));
        }).ToList();
    }

    private static decimal? MarginPct(decimal revenue, decimal margin) => revenue == 0 ? null : Math.Round(margin * 100m / revenue, 1);

    private const string MarginNote = "Doanh thu = tiền hàng trước thuế sau voucher của hoá đơn đã phát hành; giá vốn chốt lúc phát hành hoá đơn (hoá đơn phát hành trước khi có tính năng này dùng giá vốn hiện tại). Chưa trừ hàng trả / hoàn tiền.";

    private static async Task<ReportResult> MarginByProduct(ReportContext x)
    {
        var top = Math.Clamp(x.Filter.Top ?? 50, 1, 500);
        var lines = await MarginLinesAsync(x);
        var r = new ReportResult()
            .Col(T("Mã")).Col(T("Hàng hoá / dịch vụ")).Col(T("Nhóm")).Col(T("Số lượng"), K.Number)
            .Col(T("Doanh thu"), K.Money).Col(T("Giá vốn"), K.Money).Col(T("Lãi gộp"), K.Money).Col(T("Tỷ suất lãi gộp"), K.Percent);
        r.LinkColumn = 1;
        foreach (var g in lines.GroupBy(l => (object?)l.ProductId ?? "~" + l.Name).OrderByDescending(g => g.Sum(l => l.Revenue - l.Cost)).Take(top))
        {
            var a = g.First(); var rev = g.Sum(l => l.Revenue); var cost = g.Sum(l => l.Cost);
            r.AddLink(a.ProductId.HasValue ? $"/Stock/Card?productId={a.ProductId}" : null, a.Code, a.Name, a.Category, g.Sum(l => l.Quantity), rev, cost, rev - cost, MarginPct(rev, rev - cost));
        }
        r.AutoTotals(T("Tổng cộng"));
        r.Totals![7] = MarginPct(lines.Sum(l => l.Revenue), lines.Sum(l => l.Revenue - l.Cost));
        r.Note = T(MarginNote);
        return r.Chart(1, 6);
    }

    private static async Task<ReportResult> MarginByCategory(ReportContext x)
    {
        var lines = await MarginLinesAsync(x);
        var totalMargin = lines.Sum(l => l.Revenue - l.Cost);
        var r = new ReportResult()
            .Col(T("Nhóm hàng")).Col(T("Số mặt hàng"), K.Number, false)
            .Col(T("Doanh thu"), K.Money).Col(T("Giá vốn"), K.Money).Col(T("Lãi gộp"), K.Money).Col(T("Tỷ suất lãi gộp"), K.Percent).Col(T("Tỷ trọng lãi gộp"), K.Percent);
        foreach (var g in lines.GroupBy(l => l.ProductId == null ? T("Dịch vụ / dòng tự nhập") : string.IsNullOrWhiteSpace(l.Category) ? T("Chưa phân nhóm") : l.Category!)
                     .OrderByDescending(g => g.Sum(l => l.Revenue - l.Cost)))
        {
            var rev = g.Sum(l => l.Revenue); var m = rev - g.Sum(l => l.Cost);
            r.Add(g.Key, g.Select(l => l.ProductId ?? 0).Distinct().Count(), rev, rev - m, m, MarginPct(rev, m), totalMargin == 0 ? 0 : Math.Round(m * 100m / totalMargin, 1));
        }
        r.AutoTotals(T("Tổng cộng"));
        r.Totals![5] = MarginPct(lines.Sum(l => l.Revenue), totalMargin);
        r.Note = T(MarginNote);
        return r.Chart(0, 4, ReportChartKind.Pie);
    }

    private static async Task<ReportResult> MarginByRep(ReportContext x)
    {
        var f = x.Filter; var owner = x.Owner;
        var lines = await MarginLinesAsync(x);
        var expenses = await x.Db.Expenses.AsNoTracking()
            .Where(e => (e.Status == ExpenseStatus.Approved || e.Status == ExpenseStatus.Paid) && e.ExpenseDate >= f.FromDate && e.ExpenseDate < f.ToExclusive && (owner == null || e.OwnerId == owner))
            .GroupBy(e => e.OwnerId).Select(g => new { g.Key, A = g.Sum(e => e.Amount) }).ToListAsync();
        var exp = expenses.Where(e => e.Key != null).ToDictionary(e => e.Key!.Value, e => e.A);
        var users = await SalesUsers(x);
        var names = users.ToDictionary(u => u.Id, u => u.FullName);
        var ids = lines.Where(l => l.OwnerId != null).Select(l => l.OwnerId!.Value).Concat(exp.Keys).Distinct();
        var r = new ReportResult()
            .Col(T("Nhân viên")).Col(T("Doanh thu"), K.Money).Col(T("Giá vốn"), K.Money).Col(T("Lãi gộp"), K.Money).Col(T("Tỷ suất lãi gộp"), K.Percent)
            .Col(T("Chi phí bán hàng"), K.Money).Col(T("Lãi sau chi phí"), K.Money);
        var extraNames = await x.Db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        foreach (var id in ids.OrderByDescending(id => lines.Where(l => l.OwnerId == id).Sum(l => l.Revenue - l.Cost)))
        {
            var mine = lines.Where(l => l.OwnerId == id).ToList();
            var rev = mine.Sum(l => l.Revenue); var cost = mine.Sum(l => l.Cost); var e = exp.GetValueOrDefault(id);
            r.Add(names.GetValueOrDefault(id) ?? extraNames.GetValueOrDefault(id) ?? "#" + id, rev, cost, rev - cost, MarginPct(rev, rev - cost), e, rev - cost - e);
        }
        r.AutoTotals(T("Tổng cộng"));
        r.Totals![4] = MarginPct(lines.Sum(l => l.Revenue), lines.Sum(l => l.Revenue - l.Cost));
        r.Note = T(MarginNote);
        return r.Chart(0, 6);
    }

    private static async Task<ReportResult> StockMovementReport(ReportContext x)
    {
        var f = x.Filter;
        var opening = await x.Db.StockMovements.Where(m => m.MoveDate < f.FromDate).GroupBy(m => m.ProductId).Select(g => new { g.Key, Q = g.Sum(m => m.Quantity) }).ToDictionaryAsync(g => g.Key, g => g.Q);
        var moves = await x.Db.StockMovements.AsNoTracking().Where(m => m.MoveDate >= f.FromDate && m.MoveDate < f.ToExclusive)
            .Select(m => new { m.ProductId, m.Kind, m.Quantity, m.StockDocumentId }).ToListAsync();
        // Bút toán hủy phiếu kho tính vào loại của phiếu gốc
        var docIds = moves.Where(m => m.Kind == StockMoveKind.Cancellation && m.StockDocumentId != null).Select(m => m.StockDocumentId!.Value).Distinct().ToList();
        var docKinds = await x.Db.StockDocuments.Where(d => docIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Kind);
        string Bucket(StockMoveKind k, int? docId) => k switch
        {
            StockMoveKind.Receipt => "in", StockMoveKind.Return => "ret", StockMoveKind.Delivery or StockMoveKind.DeliveryReversal => "del", StockMoveKind.Issue => "out",
            StockMoveKind.SupplierReturn => "sup", StockMoveKind.Adjustment => "adj", StockMoveKind.TransferIn or StockMoveKind.TransferOut => "tr",
            StockMoveKind.Cancellation => docId.HasValue && docKinds.TryGetValue(docId.Value, out var dk) ? dk switch
            {
                StockDocKind.Receipt => "in", StockDocKind.Return => "ret", StockDocKind.Issue => "out", StockDocKind.SupplierReturn => "sup", StockDocKind.Adjustment => "adj", _ => "tr"
            } : "adj",
            _ => "adj"
        };
        var sums = moves.GroupBy(m => (m.ProductId, B: Bucket(m.Kind, m.StockDocumentId))).ToDictionary(g => g.Key, g => g.Sum(m => m.Quantity));
        var pids = opening.Keys.Concat(moves.Select(m => m.ProductId)).Distinct().ToList();
        var products = await x.Db.Products.AsNoTracking().Where(p => pids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        var r = new ReportResult()
            .Col(T("Mã")).Col(T("Hàng hoá")).Col(T("ĐVT")).Col(T("Tồn đầu kỳ"), K.Number).Col(T("Nhập mua"), K.Number).Col(T("Nhập hàng trả"), K.Number)
            .Col(T("Xuất giao hàng"), K.Number).Col(T("Xuất khác"), K.Number).Col(T("Trả nhà cung cấp"), K.Number).Col(T("Kiểm kê ±"), K.Number).Col(T("Tồn cuối kỳ"), K.Number);
        r.LinkColumn = 1;
        decimal S(int p, string b) => sums.GetValueOrDefault((p, b));
        foreach (var p in pids.Where(products.ContainsKey).OrderBy(p => products[p].Name))
        {
            var o = opening.GetValueOrDefault(p);
            var close = o + moves.Where(m => m.ProductId == p).Sum(m => m.Quantity);
            if (o == 0 && close == 0 && !moves.Any(m => m.ProductId == p && Bucket(m.Kind, m.StockDocumentId) != "tr")) continue;
            r.AddLink($"/Stock/Card?productId={p}", products[p].Code, products[p].Name, products[p].Unit, o, S(p, "in"), S(p, "ret"), -S(p, "del"), -S(p, "out"), -S(p, "sup"), S(p, "adj"), close);
        }
        r.Note = T("Xuất ghi số dương; kiểm kê ghi chênh lệch có dấu. Bút toán hủy phiếu tính vào loại phiếu gốc; chuyển kho nội bộ không làm đổi tồn toàn công ty nên không hiện.");
        return r.AutoTotals(T("Tổng cộng"));
    }

    private static async Task<ReportResult> SlowMovingReport(ReportContext x)
    {
        var f = x.Filter; var top = Math.Clamp(x.Filter.Top ?? 50, 1, 500);
        var onHand = await x.Db.StockMovements.GroupBy(m => m.ProductId).Select(g => new { g.Key, Q = g.Sum(m => m.Quantity) }).Where(g => g.Q > 0).ToDictionaryAsync(g => g.Key, g => g.Q);
        var ids = onHand.Keys.ToList();
        var sold = await x.Db.StockMovements.Where(m => ids.Contains(m.ProductId) && (m.Kind == StockMoveKind.Delivery || m.Kind == StockMoveKind.DeliveryReversal) && m.MoveDate >= f.FromDate && m.MoveDate < f.ToExclusive)
            .GroupBy(m => m.ProductId).Select(g => new { g.Key, Q = -g.Sum(m => m.Quantity) }).ToDictionaryAsync(g => g.Key, g => g.Q);
        var lastOut = await x.Db.StockMovements.Where(m => ids.Contains(m.ProductId) && m.Quantity < 0 && (m.Kind == StockMoveKind.Delivery || m.Kind == StockMoveKind.Issue))
            .GroupBy(m => m.ProductId).Select(g => new { g.Key, D = g.Max(m => m.MoveDate) }).ToDictionaryAsync(g => g.Key, g => g.D);
        var firstIn = await x.Db.StockMovements.Where(m => ids.Contains(m.ProductId) && m.Quantity > 0)
            .GroupBy(m => m.ProductId).Select(g => new { g.Key, D = g.Min(m => m.MoveDate) }).ToDictionaryAsync(g => g.Key, g => g.D);
        var products = await x.Db.Products.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        var days = Math.Max(1, (f.ToExclusive - f.FromDate).Days);
        var today = DateTime.Today;
        var r = new ReportResult()
            .Col(T("Mã")).Col(T("Hàng hoá")).Col(T("Tồn kho"), K.Number).Col(T("Giá trị tồn"), K.Money).Col(T("Bán trong kỳ"), K.Number)
            .Col(T("Xuất gần nhất"), K.Date).Col(T("Số ngày không xuất"), K.Number, false).Col(T("Số ngày tồn đủ bán"), K.Number, false);
        r.LinkColumn = 1;
        var rows = ids.Where(products.ContainsKey).Select(p =>
        {
            var lo = lastOut.TryGetValue(p, out var d) ? d : (DateTime?)null;
            var idle = (today - (lo ?? (firstIn.TryGetValue(p, out var fi) ? fi : today))).Days;
            var s = sold.GetValueOrDefault(p);
            return (p, lo, idle, s, cover: s > 0 ? Math.Round(onHand[p] / (s / days), 0) : (decimal?)null, value: Math.Round(onHand[p] * products[p].CostPrice, 0));
        }).OrderByDescending(t => t.idle).ThenByDescending(t => t.value).Take(top);
        foreach (var t in rows)
            r.AddLink($"/Stock/Card?productId={t.p}", products[t.p].Code, products[t.p].Name, onHand[t.p], t.value, t.s, t.lo, t.idle, t.cover);
        r.Note = T("Số ngày không xuất tính từ lần xuất bán / xuất khác gần nhất (chưa xuất bao giờ thì từ lần nhập đầu tiên). Số ngày tồn đủ bán = tồn ÷ lượng bán bình quân mỗi ngày trong kỳ (trống = không bán được trong kỳ).");
        return r.AutoTotals(T("Tổng cộng")).Chart(1, 3);
    }

    private static async Task<ReportResult> PurchasesBySupplier(ReportContext x)
    {
        var f = x.Filter; var today = DateTime.Today;
        var pos = await x.Db.PurchaseOrders.AsNoTracking().Include(p => p.Lines)
            .Where(p => p.Status != PurchaseStatus.Draft && p.Status != PurchaseStatus.Pending && p.Status != PurchaseStatus.Cancelled && p.OrderDate >= f.FromDate && p.OrderDate < f.ToExclusive).ToListAsync();
        var poIds = pos.Select(p => p.Id).ToList();
        var lastReceipt = await x.Db.StockDocuments.Where(d => d.PurchaseOrderId != null && poIds.Contains(d.PurchaseOrderId.Value) && d.Kind == StockDocKind.Receipt && !d.IsCancelled)
            .GroupBy(d => d.PurchaseOrderId!.Value).Select(g => new { g.Key, D = g.Max(d => d.DocDate) }).ToDictionaryAsync(g => g.Key, g => g.D);
        var returns = await x.Db.StockDocuments.Where(d => d.Kind == StockDocKind.SupplierReturn && !d.IsCancelled && d.SupplierId != null && d.DocDate >= f.FromDate && d.DocDate < f.ToExclusive)
            .GroupBy(d => d.SupplierId!.Value).Select(g => new { g.Key, V = g.Sum(d => d.ReturnValue ?? 0) }).ToDictionaryAsync(g => g.Key, g => g.V);
        var paid = await x.Db.SupplierPayments.Where(p => p.PaymentDate >= f.FromDate && p.PaymentDate < f.ToExclusive)
            .GroupBy(p => p.SupplierId).Select(g => new { g.Key, A = g.Sum(p => p.Amount) }).ToDictionaryAsync(g => g.Key, g => g.A);
        var sids = pos.Select(p => p.SupplierId).Concat(returns.Keys).Concat(paid.Keys).Distinct().ToList();
        var suppliers = await x.Db.Suppliers.AsNoTracking().Where(s => sids.Contains(s.Id)).ToDictionaryAsync(s => s.Id);
        var r = new ReportResult()
            .Col(T("Nhà cung cấp")).Col(T("Số đơn"), K.Number).Col(T("Giá trị đặt"), K.Money).Col(T("Đã nhận (gồm VAT)"), K.Money).Col(T("Hàng trả lại"), K.Money)
            .Col(T("Đã trả trong kỳ"), K.Money).Col(T("Đơn đang trễ"), K.Number).Col(T("Giao đúng hẹn"), K.Percent);
        r.LinkColumn = 0;
        foreach (var sid in sids.Where(suppliers.ContainsKey).OrderByDescending(s => pos.Where(p => p.SupplierId == s).Sum(p => p.Total)))
        {
            var mine = pos.Where(p => p.SupplierId == sid).ToList();
            var done = mine.Where(p => p.Lines.All(l => l.ReceivedQty >= l.Quantity) && p.ExpectedDate.HasValue && lastReceipt.ContainsKey(p.Id)).ToList();
            var onTime = done.Count(p => lastReceipt[p.Id] <= p.ExpectedDate!.Value.Date);
            r.AddLink($"/Suppliers/Details/{sid}", suppliers[sid].Name, mine.Count, mine.Sum(p => p.Total), mine.Sum(p => p.ReceivedValue), returns.GetValueOrDefault(sid), paid.GetValueOrDefault(sid),
                mine.Count(p => p.IsLate), done.Count == 0 ? null : Math.Round(onTime * 100m / done.Count, 1));
        }
        r.Note = T("Đơn mua đặt trong kỳ (đã đặt hàng trở đi). Giao đúng hẹn = đơn đã nhận đủ có lần nhận cuối không muộn hơn ngày dự kiến.");
        return r.AutoTotals(T("Tổng cộng")).Chart(0, 2);
    }
}

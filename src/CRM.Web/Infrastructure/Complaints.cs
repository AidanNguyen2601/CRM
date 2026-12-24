using CRM.Web.Data;
using CRM.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Infrastructure;

/// <summary>Khiếu nại & đổi trả: lập khiếu nại (từ phiếu hỗ trợ), hàng trả, hoàn tiền qua phiếu chi có duyệt, đổi thiết bị, bù voucher, nhắc quá hạn</summary>
public class ComplaintService
{
    private readonly CrmDbContext _db;
    private readonly NotificationService _notify;
    private readonly ApprovalService _approvals;
    private readonly VoucherService _vouchers;
    private readonly LoyaltyService _loyalty;
    private readonly InventoryService _stock;
    public ComplaintService(CrmDbContext db, NotificationService notify, ApprovalService approvals, VoucherService vouchers, LoyaltyService loyalty, InventoryService stock)
    { _db = db; _notify = notify; _approvals = approvals; _vouchers = vouchers; _loyalty = loyalty; _stock = stock; }

    /// <summary>Số lượng hàng trả đã nhập lại kho theo từng dòng hàng trả (phiếu nhập hàng trả chưa hủy)</summary>
    public async Task<Dictionary<int, decimal>> ReturnedAsync(int complaintId) =>
        await _db.StockDocumentLines.Where(l => l.ComplaintLineId != null && l.StockDocument!.ComplaintId == complaintId && l.StockDocument.Kind == StockDocKind.Return && !l.StockDocument.IsCancelled)
            .GroupBy(l => l.ComplaintLineId!.Value).Select(g => new { g.Key, Q = g.Sum(l => l.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Q);

    /// <summary>Nhập lại kho hàng khách trả (chọn kho: hàng tốt bán tiếp / kho hàng lỗi); không vượt số lượng trả còn lại</summary>
    public async Task<(StockDocument? Doc, string? Error)> ReceiveReturnAsync(Complaint c, int warehouseId, IDictionary<int, decimal> qty, string? note, int userId)
    {
        var lines = await _db.ComplaintLines.AsNoTracking().Where(l => l.ComplaintId == c.Id && l.ProductId != null).ToListAsync();
        var done = await ReturnedAsync(c.Id);
        var customer = await _db.Customers.IgnoreQueryFilters().Where(x => x.Id == c.CustomerId).Select(x => x.Name).FirstOrDefaultAsync();
        var doc = new StockDocument
        {
            Kind = StockDocKind.Return, WarehouseId = warehouseId, DocDate = DateTime.Today, Partner = customer, ComplaintId = c.Id,
            Notes = Cut(string.IsNullOrWhiteSpace(note) ? I18n.T("Hàng trả theo khiếu nại {0}", c.Number) : I18n.T("Hàng trả theo khiếu nại {0}", c.Number) + " · " + note.Trim(), 500)
        };
        foreach (var l in lines)
        {
            var q = Math.Round(qty.TryGetValue(l.Id, out var v) ? v : 0, 2);
            if (q <= 0) continue;
            var room = l.Quantity - done.GetValueOrDefault(l.Id);
            if (q > room) return (null, I18n.T("{0}: chỉ còn {1} chưa nhập kho.", l.Description, Math.Max(0, room).ToQty()));
            doc.Lines.Add(new StockDocumentLine { ProductId = l.ProductId!.Value, Quantity = q, ComplaintLineId = l.Id });
        }
        if (doc.Lines.Count == 0) return (null, I18n.T("Nhập số lượng nhập kho cho ít nhất một dòng hàng trả."));
        return await _stock.PostAsync(doc, userId) is { } err ? (null, err) : (doc, null);
    }

    /// <summary>Xuất kho hàng đổi cho khách (phiếu xuất kho khác gắn khiếu nại)</summary>
    public async Task<(StockDocument? Doc, string? Error)> IssueReplacementAsync(Complaint c, int warehouseId, int productId, decimal qty, string? note, int userId)
    {
        if (qty <= 0) return (null, I18n.T("Số lượng phải lớn hơn 0."));
        var customer = await _db.Customers.IgnoreQueryFilters().Where(x => x.Id == c.CustomerId).Select(x => x.Name).FirstOrDefaultAsync();
        var doc = new StockDocument
        {
            Kind = StockDocKind.Issue, WarehouseId = warehouseId, DocDate = DateTime.Today, Partner = customer, ComplaintId = c.Id,
            Notes = Cut(string.IsNullOrWhiteSpace(note) ? I18n.T("Xuất hàng đổi theo khiếu nại {0}", c.Number) : I18n.T("Xuất hàng đổi theo khiếu nại {0}", c.Number) + " · " + note.Trim(), 500),
            Lines = { new StockDocumentLine { ProductId = productId, Quantity = Math.Round(qty, 2) } }
        };
        return await _stock.PostAsync(doc, userId) is { } err ? (null, err) : (doc, null);
    }

    private async Task<string> NextAsync(string prefix, IQueryable<string> numbers)
    {
        var p = $"{prefix}-{DateTime.Today:yyyy}-";
        var n = await numbers.CountAsync(x => x.StartsWith(p)) + 1;
        string no;
        do no = $"{p}{n++:0000}"; while (await numbers.AnyAsync(x => x == no));
        return no;
    }

    public Task<string> NextNumberAsync() => NextAsync("KN", _db.Complaints.Select(c => c.Number));
    private Task<string> NextRefundNumberAsync() => NextAsync("PC", _db.Refunds.Select(r => r.Number));

    /// <summary>Khiếu nại mới từ phiếu hỗ trợ (chưa lưu): chép khách, người liên hệ, thiết bị / sản phẩm, nội dung</summary>
    public async Task<Complaint> FromTicketAsync(Ticket t, int userId) => new()
    {
        Number = await NextNumberAsync(), CustomerId = t.CustomerId ?? 0, ContactId = t.ContactId, AssetId = t.AssetId, ProductId = t.ProductId, TicketId = t.Id,
        Subject = t.Subject, Description = t.Description, Category = t.AssetId.HasValue ? ComplaintCategory.Warranty : ComplaintCategory.ProductQuality,
        Severity = t.Priority >= TicketPriority.High ? ComplaintSeverity.High : ComplaintSeverity.Medium,
        OwnerId = t.OwnerId ?? userId, CreatedById = userId, CreatedAt = DateTime.Now, DueDate = DateTime.Today.AddDays(7)
    };

    /// <summary>Ghi lại hàng trả / đổi theo dòng hoá đơn (thay thế danh sách cũ). Trả về số tiền gợi ý hoàn (đã gồm VAT của hoá đơn).</summary>
    public async Task<decimal> SetLinesAsync(Complaint c, Dictionary<int, decimal> qtyByInvoiceLine)
    {
        _db.ComplaintLines.RemoveRange(await _db.ComplaintLines.Where(l => l.ComplaintId == c.Id).ToListAsync());
        if (c.InvoiceId is not int iid) { await _db.SaveChangesAsync(); return 0; }
        var inv = await _db.Invoices.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(i => i.Id == iid);
        var lines = await _db.InvoiceLines.AsNoTracking().Where(l => l.InvoiceId == iid).ToDictionaryAsync(l => l.Id);
        decimal sub = 0;
        foreach (var (lineId, qty) in qtyByInvoiceLine)
        {
            if (qty <= 0 || !lines.TryGetValue(lineId, out var l)) continue;
            var q = Math.Min(qty, l.Quantity);
            var unit = l.Quantity > 0 ? Math.Round(l.LineTotal / l.Quantity, 0) : l.UnitPrice;
            var amount = Math.Round(unit * q, 0);
            _db.ComplaintLines.Add(new ComplaintLine { ComplaintId = c.Id, InvoiceLineId = l.Id, ProductId = l.ProductId, Description = l.Description.Length > 500 ? l.Description[..500] : l.Description, Quantity = q, UnitPrice = unit, Amount = amount });
            sub += amount;
        }
        await _db.SaveChangesAsync();
        // Tiền hàng trả (sau giảm theo voucher của hoá đơn, theo tỷ lệ) + VAT
        if (inv != null && inv.SubTotal > 0 && inv.VoucherDiscount > 0) sub = Math.Round(sub * (1 - inv.VoucherDiscount / inv.SubTotal), 0);
        return Math.Round(sub * (1 + (inv?.VatPercent ?? 0) / 100m), 0);
    }

    /// <summary>
    /// Lập phiếu chi hoàn tiền. Chính sách duyệt hoàn tiền có cấp phù hợp → gửi đề nghị duyệt (chờ duyệt); không cần duyệt → chờ chi.
    /// Không cho hoàn vượt số khách đã thanh toán của hoá đơn (trừ các phiếu chi trước).
    /// </summary>
    public async Task<(Refund? Refund, string? Error)> RequestRefundAsync(Complaint c, decimal amount, string? method, string? reason, int userId)
    {
        if (amount <= 0) return (null, I18n.T("Số tiền hoàn phải lớn hơn 0."));
        if (c.InvoiceId is int iid)
        {
            var paid = await _db.Invoices.IgnoreQueryFilters().Where(i => i.Id == iid).Select(i => i.PaidAmount).FirstOrDefaultAsync();
            var refunded = await _db.Refunds.Where(r => r.InvoiceId == iid && r.Status != RefundStatus.Cancelled).SumAsync(r => (decimal?)r.Amount) ?? 0;
            if (amount > paid - refunded) return (null, I18n.T("Số tiền hoàn vượt số khách đã thanh toán cho hoá đơn ({0} đ, đã hoàn {1} đ).", paid.ToMoney(), refunded.ToMoney()));
        }
        var r = new Refund
        {
            Number = await NextRefundNumberAsync(), CustomerId = c.CustomerId, ComplaintId = c.Id, InvoiceId = c.InvoiceId, Amount = Math.Round(amount, 0),
            Method = string.IsNullOrWhiteSpace(method) ? I18n.T("Chuyển khoản") : method.Trim(), Reason = Cut(reason?.Trim(), 500) ?? Cut(c.Subject, 500),
            CreatedById = userId, CreatedAt = DateTime.Now
        };
        _db.Refunds.Add(r);
        await _db.SaveChangesAsync();
        var policy = await _approvals.PolicyAsync();
        if (policy.LevelsFor(ApprovalKind.Refund, r.Amount).Count == 0) r.Status = RefundStatus.Approved;
        else
        {
            var branch = await _db.Customers.IgnoreQueryFilters().Where(x => x.Id == c.CustomerId).Select(x => x.BranchId).FirstOrDefaultAsync();
            var (_, err) = await _approvals.SubmitAsync(ApprovalKind.Refund, nameof(Refund), r.Id, I18n.T("Hoàn tiền {0} – khiếu nại {1}", r.Number, c.Number), r.Amount, r.Amount, branch, r.Reason, userId);
            if (err != null) r.Status = RefundStatus.Approved;
        }
        if (c.Resolution == ComplaintResolution.None) c.Resolution = ComplaintResolution.Refund;
        if (c.Status == ComplaintStatus.New) c.Status = ComplaintStatus.InProgress;
        await _db.SaveChangesAsync();
        return (r, null);
    }

    /// <summary>Gửi lại đề nghị duyệt cho phiếu chi bị từ chối / rút lại</summary>
    public async Task<string?> ResubmitAsync(Refund r, Complaint c, int userId)
    {
        if (r.Status != RefundStatus.Pending) return I18n.T("Phiếu chi không ở trạng thái chờ duyệt.");
        var branch = await _db.Customers.IgnoreQueryFilters().Where(x => x.Id == c.CustomerId).Select(x => x.BranchId).FirstOrDefaultAsync();
        var (_, err) = await _approvals.SubmitAsync(ApprovalKind.Refund, nameof(Refund), r.Id, I18n.T("Hoàn tiền {0} – khiếu nại {1}", r.Number, c.Number), r.Amount, r.Amount, branch, r.Reason, userId);
        return err;
    }

    /// <summary>Ghi đã chi tiền cho khách (phiếu chi đã duyệt) và thu hồi điểm thưởng tương ứng. Trả về (lỗi, số điểm đã thu hồi).</summary>
    public async Task<(string? Error, int Points)> MarkPaidAsync(Refund r, string? reference, DateTime? paidAt, int? userId = null)
    {
        if (r.Status != RefundStatus.Approved) return (I18n.T("Phiếu chi chưa được duyệt."), 0);
        r.Status = RefundStatus.Paid; r.PaidAt = (paidAt ?? DateTime.Today).Date; r.Reference = string.IsNullOrWhiteSpace(reference) ? r.Reference : Cut(reference.Trim(), 100);
        await _db.SaveChangesAsync();
        var points = await _loyalty.ReverseForRefundAsync(r.CustomerId, r.InvoiceId, r.Amount, r.Number, userId);
        return (null, points);
    }

    /// <summary>Đổi thiết bị lỗi: ngừng theo dõi thiết bị cũ, tạo thiết bị mới (serial mới); giữ hạn bảo hành cũ hoặc bảo hành lại từ đầu</summary>
    public async Task<CustomerAsset?> ReplaceAssetAsync(Complaint c, string? newSerial, bool freshWarranty, int userId)
    {
        if (c.AssetId is not int aid) return null;
        var old = await _db.CustomerAssets.Include(a => a.Product).FirstOrDefaultAsync(a => a.Id == aid && a.CustomerId == c.CustomerId);
        if (old == null || old.IsRetired) return null;
        var today = DateTime.Today;
        var n = new CustomerAsset
        {
            CustomerId = old.CustomerId, ProductId = old.ProductId, Name = old.Name, SerialNumber = string.IsNullOrWhiteSpace(newSerial) ? null : newSerial.Trim(), Quantity = old.Quantity,
            Location = old.Location, InvoiceId = old.InvoiceId, ContractId = old.ContractId, ServiceContractId = old.ServiceContractId, InstalledAt = today,
            WarrantyEnd = freshWarranty && old.Product?.WarrantyMonths > 0 ? today.AddMonths(old.Product.WarrantyMonths.Value).AddDays(-1) : old.WarrantyEnd,
            MaintenanceMonths = old.MaintenanceMonths, NextMaintenanceDate = old.MaintenanceMonths > 0 ? today.AddMonths(old.MaintenanceMonths.Value) : null,
            Notes = Cut(I18n.T("Đổi cho thiết bị {0} theo khiếu nại {1}", old.SerialNumber ?? old.Name, c.Number), 500), CreatedById = userId, CreatedAt = DateTime.Now
        };
        _db.CustomerAssets.Add(n);
        old.IsRetired = true;
        old.Notes = Cut((string.IsNullOrEmpty(old.Notes) ? "" : old.Notes + " · ") + I18n.T("Đã đổi theo khiếu nại {0}", c.Number), 500);
        await _db.SaveChangesAsync();
        _db.AssetVisits.Add(new AssetVisit { AssetId = old.Id, VisitDate = today, Kind = AssetVisitKind.Warranty, Notes = I18n.T("Đổi thiết bị mới theo khiếu nại {0}", c.Number), CreatedById = userId, CreatedAt = DateTime.Now });
        c.ReplacementAssetId = n.Id;
        if (c.Resolution == ComplaintResolution.None) c.Resolution = ComplaintResolution.Replace;
        if (c.Status == ComplaintStatus.New) c.Status = ComplaintStatus.InProgress;
        await _db.SaveChangesAsync();
        return n;
    }

    /// <summary>Bù voucher cá nhân cho khách từ một chương trình khuyến mãi đang chạy</summary>
    public async Task<(Voucher? Voucher, string? Error)> CompensateAsync(Complaint c, int promotionId, int userId)
    {
        var p = await _db.Promotions.FirstOrDefaultAsync(x => x.Id == promotionId);
        if (p == null || !p.IsRunning(DateTime.Today)) return (null, I18n.T("Chương trình khuyến mãi không còn hiệu lực."));
        var v = await _vouchers.IssueAsync(p, c.CustomerId, userId, prefix: "KN");
        await _db.SaveChangesAsync();
        c.VoucherId = v.Id;
        if (c.Resolution == ComplaintResolution.None) c.Resolution = ComplaintResolution.Compensation;
        if (c.Status == ComplaintStatus.New) c.Status = ComplaintStatus.InProgress;
        await _db.SaveChangesAsync();
        return (v, null);
    }

    /// <summary>Nhắc người xử lý khiếu nại quá hạn (một lần mỗi khiếu nại)</summary>
    public async Task<int> RemindOverdueAsync(CancellationToken ct = default)
    {
        var today = DateTime.Today;
        var list = await _db.Complaints.Include(c => c.Customer)
            .Where(c => (c.Status == ComplaintStatus.New || c.Status == ComplaintStatus.InProgress) && c.DueDate < today && c.OverdueNotifiedAt == null)
            .OrderBy(c => c.DueDate).Take(200).ToListAsync(ct);
        foreach (var c in list)
        {
            _notify.Add(c.OwnerId ?? c.Customer?.OwnerId, "ticket", I18n.T("Khiếu nại {0} của {1} quá hạn xử lý ({2})", c.Number, c.Customer?.Name ?? "", c.DueDate.ToString("dd/MM/yyyy")), $"/Complaints/Details/{c.Id}");
            c.OverdueNotifiedAt = DateTime.Now;
        }
        if (list.Count > 0) await _db.SaveChangesAsync(ct);
        return list.Count;
    }

    private static string? Cut(string? s, int n) => s == null ? null : s.Length <= n ? s : s[..n];
}

using System.Security.Cryptography;
using CRM.Web.Data;
using CRM.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Infrastructure;

/// <summary>Kết quả kiểm tra mã voucher cho một chứng từ</summary>
public record VoucherCheck(bool Ok, string? Error, Voucher? Voucher, decimal Amount);

/// <summary>
/// Khuyến mãi & voucher: kiểm tra mã, tính tiền giảm, giữ chỗ / tính đã dùng / trả lượt theo trạng thái báo giá – hoá đơn,
/// phát mã cá nhân (thủ công, hàng loạt, từ hành trình).
/// </summary>
public class VoucherService
{
    // Bỏ các ký tự dễ nhầm (0/O, 1/I/L)
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    private readonly CrmDbContext _db;
    public VoucherService(CrmDbContext db) => _db = db;

    public static string Normalize(string? code) => (code ?? "").Trim().ToUpperInvariant();

    /// <summary>Mô tả mức giảm: "10% (tối đa 200.000 đ)" / "100.000 đ"</summary>
    public static string Describe(Promotion p) => p.Kind == DiscountKind.Percent
        ? p.Value.ToString("0.##") + "%" + (p.MaxDiscount > 0 ? " " + I18n.T("(tối đa {0} đ)", p.MaxDiscount.ToMoney()) : "")
        : p.Value.ToMoney() + " đ";

    public static decimal AmountFor(Promotion p, decimal baseAmount)
    {
        if (baseAmount <= 0) return 0;
        var a = p.Kind == DiscountKind.Percent ? Math.Round(baseAmount * p.Value / 100m, 0) : p.Value;
        if (p.Kind == DiscountKind.Percent && p.MaxDiscount > 0) a = Math.Min(a, p.MaxDiscount);
        return Math.Clamp(Math.Round(a, 0), 0, baseAmount);
    }

    /// <summary>
    /// Kiểm tra mã cho khách hàng và giá trị đơn (tiền hàng sau chiết khấu, trước thuế). quoteId / invoiceId: chứng từ đang áp
    /// (lượt của chính chứng từ này không bị tính vào giới hạn).
    /// </summary>
    public async Task<VoucherCheck> CheckAsync(string? code, int? customerId, decimal baseAmount, int? quoteId = null, int? invoiceId = null, CancellationToken ct = default)
    {
        code = Normalize(code);
        if (code.Length == 0) return new(false, I18n.T("Chưa nhập mã voucher."), null, 0);
        var v = await _db.Vouchers.Include(x => x.Promotion).FirstOrDefaultAsync(x => x.Code == code, ct);
        var today = DateTime.Today;
        if (v == null || v.Promotion == null) return new(false, I18n.T("Mã voucher không tồn tại."), null, 0);
        var p = v.Promotion;
        if (v.IsRevoked || !p.IsActive) return new(false, I18n.T("Mã voucher đã bị thu hồi hoặc chương trình đã dừng."), v, 0);
        if (p.StartDate.Date > today) return new(false, I18n.T("Chương trình khuyến mãi bắt đầu từ {0}.", p.StartDate.ToDate()), v, 0);
        if (p.EndDate?.Date < today || v.ExpiresAt?.Date < today) return new(false, I18n.T("Mã voucher đã hết hạn."), v, 0);
        if (v.CustomerId.HasValue && v.CustomerId != customerId) return new(false, I18n.T("Mã voucher dành riêng cho khách hàng khác."), v, 0);
        if (baseAmount < p.MinOrder) return new(false, I18n.T("Đơn hàng chưa đạt giá trị tối thiểu {0} đ để dùng mã này.", p.MinOrder.ToMoney()), v, 0);

        var others = _db.VoucherRedemptions.Where(r => !(quoteId != null && r.QuoteId == quoteId) && !(invoiceId != null && r.InvoiceId == invoiceId));
        // Mã cá nhân chỉ dùng một lần; mã chung theo giới hạn chương trình
        if (v.CustomerId.HasValue && await others.AnyAsync(r => r.VoucherId == v.Id, ct)) return new(false, I18n.T("Mã voucher đã được dùng."), v, 0);
        if (p.UsageLimit is int limit && await others.CountAsync(r => r.Voucher!.PromotionId == p.Id, ct) >= limit)
            return new(false, I18n.T("Chương trình khuyến mãi đã hết lượt dùng."), v, 0);
        if (customerId.HasValue && p.PerCustomerLimit > 0
            && await others.CountAsync(r => r.Voucher!.PromotionId == p.Id && r.CustomerId == customerId, ct) >= p.PerCustomerLimit)
            return new(false, I18n.T("Khách hàng đã dùng hết lượt của chương trình này."), v, 0);
        var amount = AmountFor(p, baseAmount);
        return amount <= 0 ? new(false, I18n.T("Mã voucher không giảm được cho đơn này."), v, 0) : new(true, null, v, amount);
    }

    /// <summary>Áp / bỏ voucher của báo giá nháp (gọi sau khi đã tính lại tiền và có Id). Trả về lỗi nếu mã không dùng được (khi đó bỏ voucher).</summary>
    public async Task<string?> ApplyAsync(Quote q, int? userId, CancellationToken ct = default)
    {
        var error = await ApplyCoreAsync(q.VoucherCode, q.CustomerId, q.SubTotal - q.DiscountAmount, q.Id, null, userId, ct, (code, amount) => { q.VoucherCode = code; q.VoucherDiscount = amount; });
        q.Recalculate();
        return error;
    }

    public async Task<string?> ApplyAsync(Invoice inv, int? userId, CancellationToken ct = default)
    {
        var error = await ApplyCoreAsync(inv.VoucherCode, inv.CustomerId, inv.SubTotal, null, inv.Id, userId, ct, (code, amount) => { inv.VoucherCode = code; inv.VoucherDiscount = amount; });
        inv.Recalculate();
        return error;
    }

    private async Task<string?> ApplyCoreAsync(string? code, int? customerId, decimal baseAmount, int? quoteId, int? invoiceId, int? userId, CancellationToken ct, Action<string?, decimal> set)
    {
        var existing = await _db.VoucherRedemptions.Where(r => (quoteId != null && r.QuoteId == quoteId) || (invoiceId != null && r.InvoiceId == invoiceId)).ToListAsync(ct);
        code = Normalize(code);
        if (code.Length == 0)
        {
            _db.VoucherRedemptions.RemoveRange(existing);
            set(null, 0);
            return null;
        }
        var check = await CheckAsync(code, customerId, baseAmount, quoteId, invoiceId, ct);
        if (!check.Ok)
        {
            _db.VoucherRedemptions.RemoveRange(existing);
            set(null, 0);
            return I18n.T("Mã voucher {0} không áp dụng được: {1}", code, check.Error ?? "");
        }
        var r = existing.FirstOrDefault(x => x.VoucherId == check.Voucher!.Id);
        _db.VoucherRedemptions.RemoveRange(existing.Where(x => x != r));
        if (r == null) _db.VoucherRedemptions.Add(r = new VoucherRedemption { VoucherId = check.Voucher!.Id, QuoteId = quoteId, InvoiceId = invoiceId, CreatedById = userId, CreatedAt = DateTime.Now });
        r.CustomerId = customerId; r.Amount = check.Amount; r.Status = RedemptionStatus.Reserved;
        set(code, check.Amount);
        return null;
    }

    /// <summary>
    /// Đồng bộ lượt dùng theo trạng thái báo giá (chưa lưu): từ chối → trả lại lượt; chấp nhận → đã dùng; trạng thái khác → giữ chỗ.
    /// Báo giá đã trả lại lượt mà được mở lại thì kiểm tra lại mã (không dùng được nữa → bỏ voucher, tính lại tiền và trả về lỗi).
    /// </summary>
    public async Task<string?> SyncAsync(Quote q, int? userId, CancellationToken ct = default)
    {
        if (q.Status == QuoteStatus.Rejected) { await ReleaseAsync(quoteId: q.Id, ct: ct); return null; }
        string? error = null;
        var reds = await _db.VoucherRedemptions.Where(r => r.QuoteId == q.Id).ToListAsync(ct);
        if (!string.IsNullOrEmpty(q.VoucherCode) && reds.Count == 0)
        {
            await _db.Entry(q).Collection(x => x.Lines).LoadAsync(ct);
            error = await ApplyAsync(q, userId, ct);
            reds = _db.VoucherRedemptions.Local.Where(r => r.QuoteId == q.Id).ToList();
        }
        foreach (var r in reds)
        {
            if (q.Status == QuoteStatus.Accepted) { r.Status = RedemptionStatus.Used; r.UsedAt ??= DateTime.Now; }
            else { r.Status = RedemptionStatus.Reserved; r.UsedAt = null; }
        }
        return error;
    }

    /// <summary>Báo giá được chấp nhận / hoá đơn phát hành → lượt dùng chính thức</summary>
    public async Task MarkUsedAsync(int? quoteId = null, int? invoiceId = null, CancellationToken ct = default)
    {
        var now = DateTime.Now;
        foreach (var r in await _db.VoucherRedemptions.Where(r => (quoteId != null && r.QuoteId == quoteId) || (invoiceId != null && r.InvoiceId == invoiceId)).ToListAsync(ct))
        {
            r.Status = RedemptionStatus.Used; r.UsedAt ??= now;
        }
    }

    /// <summary>Báo giá bị từ chối / hết hạn, hoá đơn bị huỷ / xoá → trả lại lượt dùng</summary>
    public async Task ReleaseAsync(int? quoteId = null, int? invoiceId = null, CancellationToken ct = default) =>
        _db.VoucherRedemptions.RemoveRange(await _db.VoucherRedemptions.Where(r => (quoteId != null && r.QuoteId == quoteId) || (invoiceId != null && r.InvoiceId == invoiceId)).ToListAsync(ct));

    // ================== Phát mã ==================

    public async Task<string> NewCodeAsync(string? prefix, CancellationToken ct = default)
    {
        prefix = new string(Normalize(prefix).Where(char.IsLetterOrDigit).ToArray());
        if (prefix.Length > 12) prefix = prefix[..12];
        while (true)
        {
            var code = (prefix.Length > 0 ? prefix + "-" : "") + new string(RandomNumberGenerator.GetItems<char>(Alphabet, 8));
            if (!await _db.Vouchers.AnyAsync(v => v.Code == code, ct) && !_db.Vouchers.Local.Any(v => v.Code == code)) return code;
        }
    }

    /// <summary>Phát một voucher cá nhân cho khách hàng (chưa lưu)</summary>
    public async Task<Voucher> IssueAsync(Promotion p, int customerId, int? userId, int? journeyId = null, string? prefix = null, CancellationToken ct = default)
    {
        var expires = DateTime.Today.AddDays(Math.Clamp(p.ValidDays, 1, 3650));
        if (p.EndDate.HasValue && p.EndDate.Value.Date < expires) expires = p.EndDate.Value.Date;
        var v = new Voucher { PromotionId = p.Id, Code = await NewCodeAsync(prefix, ct), CustomerId = customerId, ExpiresAt = expires, SourceJourneyId = journeyId, CreatedById = userId, IssuedAt = DateTime.Now };
        _db.Vouchers.Add(v);
        return v;
    }
}

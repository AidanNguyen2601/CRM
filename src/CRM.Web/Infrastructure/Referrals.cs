using CRM.Web.Data;
using CRM.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Infrastructure;

/// <summary>Cấu hình chương trình giới thiệu (AppSettings "referral.program")</summary>
public class ReferralSettings
{
    public const string Key = "referral.program";
    public bool Enabled { get; set; } = true;
    /// <summary>Điểm thưởng cộng cho người giới thiệu khi khách được giới thiệu thanh toán lần đầu (0 = không tặng điểm)</summary>
    public int RewardPoints { get; set; } = 50;
    /// <summary>Voucher cá nhân tặng người giới thiệu (chương trình khuyến mãi; trống = không tặng)</summary>
    public int? RewardPromotionId { get; set; }
    /// <summary>Voucher chào mừng tặng khách được giới thiệu ngay khi ghi nhận người giới thiệu</summary>
    public int? WelcomePromotionId { get; set; }
    /// <summary>Tổng tiền khách được giới thiệu đã thanh toán tối thiểu để tính thưởng</summary>
    public decimal MinPayment { get; set; }
}

/// <summary>Chương trình giới thiệu: mã giới thiệu = mã khách hàng; thưởng người giới thiệu khi khách mới thanh toán lần đầu</summary>
public class ReferralService
{
    private readonly CrmDbContext _db;
    private readonly SettingsStore _settings;
    private readonly LoyaltyService _loyalty;
    private readonly VoucherService _vouchers;
    private readonly NotificationService _notify;
    private readonly ILogger<ReferralService> _log;
    public ReferralService(CrmDbContext db, SettingsStore settings, LoyaltyService loyalty, VoucherService vouchers, NotificationService notify, ILogger<ReferralService> log)
    { _db = db; _settings = settings; _loyalty = loyalty; _vouchers = vouchers; _notify = notify; _log = log; }

    public Task<ReferralSettings> SettingsAsync() => _settings.GetAsync<ReferralSettings>(ReferralSettings.Key);

    /// <summary>Tìm khách hàng theo mã giới thiệu (mã khách hàng). selfId: chặn tự giới thiệu chính mình.</summary>
    public async Task<(int? Id, string? Error)> ResolveAsync(string? code, int? selfId = null)
    {
        code = code?.Trim();
        if (string.IsNullOrEmpty(code)) return (null, null);
        var c = await _db.Customers.IgnoreQueryFilters().AsNoTracking().Where(x => x.Code == code && x.AnonymizedAt == null).Select(x => new { x.Id }).FirstOrDefaultAsync();
        if (c == null) return (null, I18n.T("Mã giới thiệu {0} không thuộc khách hàng nào.", code));
        if (selfId.HasValue && c.Id == selfId) return (null, I18n.T("Khách hàng không thể tự giới thiệu chính mình."));
        return (c.Id, null);
    }

    public async Task<string?> CodeOfAsync(int? customerId) =>
        customerId.HasValue ? await _db.Customers.IgnoreQueryFilters().Where(c => c.Id == customerId).Select(c => c.Code).FirstOrDefaultAsync() : null;

    /// <summary>Phát voucher chào mừng cho khách vừa được ghi nhận người giới thiệu (chưa lưu). Trả về voucher hoặc null.</summary>
    public async Task<Voucher?> WelcomeAsync(int customerId, int? userId)
    {
        var s = await SettingsAsync();
        if (!s.Enabled || s.WelcomePromotionId is not int pid) return null;
        var p = await _db.Promotions.FirstOrDefaultAsync(x => x.Id == pid);
        if (p == null || !p.IsRunning(DateTime.Today)) return null;
        if (await _db.Vouchers.AnyAsync(v => v.PromotionId == pid && v.CustomerId == customerId)) return null;
        return await _vouchers.IssueAsync(p, customerId, userId, prefix: "GT");
    }

    /// <summary>
    /// Sau khi ghi phiếu thu: khách được giới thiệu đạt mức thanh toán tối thiểu lần đầu → thưởng điểm / voucher cho người giới thiệu (một lần).
    /// Lỗi không làm hỏng việc ghi phiếu thu.
    /// </summary>
    public async Task<ReferralReward?> OnPaymentAsync(Payment p)
    {
        try
        {
            var s = await SettingsAsync();
            if (!s.Enabled || p.CustomerId is not int cid) return null;
            var c = await _db.Customers.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == cid).Select(x => new { x.Id, x.Name, x.ReferredById }).FirstOrDefaultAsync();
            if (c?.ReferredById is not int rid || await _db.ReferralRewards.AnyAsync(r => r.ReferredId == cid)) return null;
            var paid = await _db.Payments.IgnoreQueryFilters().Where(x => x.CustomerId == cid).SumAsync(x => (decimal?)x.Amount) ?? 0;
            if (paid <= 0 || paid < s.MinPayment) return null;
            var referrer = await _db.Customers.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == rid && x.AnonymizedAt == null);
            if (referrer == null) return null;
            var reward = new ReferralReward { ReferrerId = rid, ReferredId = cid, PaymentId = p.Id, PaidAmount = paid, CreatedAt = DateTime.Now };
            var notes = new List<string>();
            var loyalty = await _loyalty.SettingsAsync();
            if (s.RewardPoints > 0 && loyalty.Enabled && LoyaltyService.Eligible(referrer.Type))
            {
                var r = await _loyalty.AdjustAsync(rid, s.RewardPoints, I18n.T("Thưởng giới thiệu khách hàng {0}", c.Name), null);
                if (r.Ok) { reward.Points = s.RewardPoints; notes.Add(I18n.T("{0} điểm", s.RewardPoints)); }
            }
            if (s.RewardPromotionId is int pid && await _db.Promotions.FirstOrDefaultAsync(x => x.Id == pid) is { } promo && promo.IsRunning(DateTime.Today))
            {
                var v = await _vouchers.IssueAsync(promo, rid, null, prefix: "GT");
                await _db.SaveChangesAsync();
                reward.VoucherId = v.Id; notes.Add(I18n.T("voucher {0}", v.Code));
            }
            reward.Note = notes.Count > 0 ? string.Join(", ", notes) : I18n.T("Không có phần thưởng (chưa cấu hình điểm / voucher)");
            _db.ReferralRewards.Add(reward);
            _notify.Add(referrer.OwnerId, "loyalty", I18n.T("{0} được thưởng giới thiệu ({1}) vì {2} đã thanh toán", referrer.Name, reward.Note, c.Name), $"/Customers/Details/{rid}");
            await _db.SaveChangesAsync();
            return reward;
        }
        catch (Exception ex) when (ex is DbUpdateException or InvalidOperationException)
        {
            _log.LogWarning(ex, "Không xét được thưởng giới thiệu cho phiếu thu {Number}", p.Number);
            return null;
        }
    }
}

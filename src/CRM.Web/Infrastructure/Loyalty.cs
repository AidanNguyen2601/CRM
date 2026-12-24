using CRM.Web.Data;
using CRM.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Infrastructure;

/// <summary>Hạng thành viên: xét theo tổng điểm tích lũy trọn đời, mỗi hạng có hệ số nhân điểm và ưu đãi</summary>
public class LoyaltyTierDef
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Tổng điểm tích lũy tối thiểu để đạt hạng</summary>
    public int MinPoints { get; set; }
    /// <summary>Hệ số nhân điểm khi tích điểm (1 = chuẩn, 1.25 = thêm 25%)</summary>
    public decimal EarnMultiplier { get; set; } = 1;
    /// <summary>Mức giảm giá ưu đãi gợi ý cho hạng (%) – dùng để báo giá / đàm phán</summary>
    public decimal DiscountPercent { get; set; }
    public string Color { get; set; } = "#6c757d";
    public string? Benefits { get; set; }
    /// <summary>Tên / quyền lợi hiển thị theo ngôn ngữ (các hạng mặc định có bản dịch)</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string Label => I18n.T(Name);
    [System.Text.Json.Serialization.JsonIgnore] public string? BenefitsLabel => string.IsNullOrWhiteSpace(Benefits) ? null : I18n.T(Benefits);
}

/// <summary>Cấu hình chương trình khách hàng thân thiết (AppSettings "loyalty.program")</summary>
public class LoyaltySettings
{
    public const string Key = "loyalty.program";
    public bool Enabled { get; set; } = true;
    /// <summary>Số tiền thanh toán để được 1 điểm</summary>
    public decimal SpendPerPoint { get; set; } = 10_000_000;
    /// <summary>Giá trị quy đổi của 1 điểm khi đổi thưởng (đồng)</summary>
    public decimal PointValue { get; set; } = 100_000;
    /// <summary>Điểm hết hạn sau bao nhiêu tháng kể từ ngày tích (0 = không hết hạn)</summary>
    public int ExpiryMonths { get; set; } = 12;
    /// <summary>Số điểm tối thiểu mỗi lần đổi</summary>
    public int MinRedeem { get; set; } = 10;
    /// <summary>Cho người liên hệ tự đổi điểm lấy voucher trên cổng khách hàng</summary>
    public bool PortalRedeem { get; set; } = true;
    public List<LoyaltyTierDef> Tiers { get; set; } = new()
    {
        new() { Id = 1, Name = "Thành viên", MinPoints = 0, EarnMultiplier = 1, DiscountPercent = 0, Color = "#6c757d", Benefits = "Tích điểm trên mọi khoản thanh toán" },
        new() { Id = 2, Name = "Bạc", MinPoints = 50, EarnMultiplier = 1.1m, DiscountPercent = 2, Color = "#8e9aaf", Benefits = "Nhân 1,1 lần điểm; ưu tiên hỗ trợ" },
        new() { Id = 3, Name = "Vàng", MinPoints = 150, EarnMultiplier = 1.25m, DiscountPercent = 5, Color = "#d4a017", Benefits = "Nhân 1,25 lần điểm; chiết khấu gợi ý 5%; người phụ trách riêng" },
        new() { Id = 4, Name = "Kim cương", MinPoints = 400, EarnMultiplier = 1.5m, DiscountPercent = 8, Color = "#2b8cbe", Benefits = "Nhân 1,5 lần điểm; chiết khấu gợi ý 8%; hỗ trợ ưu tiên cao nhất" }
    };

    public IEnumerable<LoyaltyTierDef> Ordered => Tiers.OrderBy(t => t.MinPoints);
    /// <summary>Hạng ứng với tổng điểm tích lũy</summary>
    public LoyaltyTierDef? TierFor(int lifetime) => Ordered.LastOrDefault(t => lifetime >= t.MinPoints) ?? Ordered.FirstOrDefault();
    public LoyaltyTierDef? TierById(int? id) => id.HasValue ? Tiers.FirstOrDefault(t => t.Id == id) : null;
    public LoyaltyTierDef? NextTier(int lifetime) => Ordered.FirstOrDefault(t => t.MinPoints > lifetime);
}

public record RedeemResult(bool Ok, string? Error = null, decimal Value = 0);
/// <summary>Chương trình đổi được bằng điểm và lý do khách chưa đổi được (null = đổi được)</summary>
public record VoucherOffer(Promotion Promotion, string? Blocked);
public record VoucherRedeemResult(bool Ok, string? Error, Voucher? Voucher);

/// <summary>Tích / đổi / điều chỉnh / hết hạn điểm thưởng và xét hạng thành viên</summary>
public class LoyaltyService
{
    private readonly CrmDbContext _db;
    private readonly SettingsStore _settings;
    private readonly NotificationService _notify;
    private readonly VoucherService _vouchers;
    public LoyaltyService(CrmDbContext db, SettingsStore settings, NotificationService notify, VoucherService vouchers) { _db = db; _settings = settings; _notify = notify; _vouchers = vouchers; }

    public static bool Eligible(CustomerType t) => t is CustomerType.Customer or CustomerType.Partner;
    public Task<LoyaltySettings> SettingsAsync() => _settings.GetAsync<LoyaltySettings>(LoyaltySettings.Key);

    private static int PointsFor(LoyaltySettings s, decimal amount, decimal multiplier) =>
        s.SpendPerPoint <= 0 || amount <= 0 ? 0 : (int)Math.Floor(amount / s.SpendPerPoint * multiplier);

    /// <summary>Tích điểm cho một phiếu thu (mỗi phiếu chỉ tích một lần). Trả về số điểm được cộng.</summary>
    public async Task<int> EarnForPaymentAsync(Payment p, CancellationToken ct = default)
    {
        var s = await SettingsAsync();
        if (!s.Enabled || p.CustomerId is not > 0) return 0;
        if (await _db.LoyaltyTransactions.AnyAsync(t => t.PaymentId == p.Id && t.Type == LoyaltyTxType.Earn, ct)) return 0;
        var c = await _db.Customers.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == p.CustomerId, ct);
        if (c == null || !Eligible(c.Type)) return 0;
        var pts = PointsFor(s, p.Amount, s.TierFor(c.LoyaltyLifetime)?.EarnMultiplier ?? 1);
        if (pts <= 0) return 0;
        _db.LoyaltyTransactions.Add(new LoyaltyTransaction
        {
            CustomerId = c.Id, Type = LoyaltyTxType.Earn, Points = pts, Remaining = pts, PaymentId = p.Id,
            ExpiresAt = s.ExpiryMonths > 0 ? p.PaymentDate.Date.AddMonths(s.ExpiryMonths) : null,
            Description = I18n.T("Thanh toán {0}: {1}", p.Number, p.Amount.ToMoney()), CreatedById = p.OwnerId, CreatedAt = DateTime.Now
        });
        await _db.SaveChangesAsync(ct);
        await RecalcAsync(c, s, ct);
        return pts;
    }

    /// <summary>Thu hồi điểm đã tích khi phiếu thu bị xóa (phần đã đổi / hết hạn không thu hồi lại)</summary>
    public async Task ReverseForPaymentAsync(int paymentId, CancellationToken ct = default)
    {
        var lots = await _db.LoyaltyTransactions.Where(t => t.PaymentId == paymentId && t.Type == LoyaltyTxType.Earn && !t.Reversed).ToListAsync(ct);
        if (lots.Count == 0) return;
        var s = await SettingsAsync();
        foreach (var lot in lots)
        {
            _db.LoyaltyTransactions.Add(new LoyaltyTransaction
            {
                CustomerId = lot.CustomerId, Type = LoyaltyTxType.Reverse, Points = -lot.Remaining, PaymentId = paymentId,
                Description = I18n.T("Thu hồi điểm do xóa phiếu thu"), CreatedAt = DateTime.Now
            });
            lot.Reversed = true; lot.Remaining = 0;
        }
        await _db.SaveChangesAsync(ct);
        foreach (var id in lots.Select(l => l.CustomerId).Distinct())
        {
            var c = await _db.Customers.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (c != null) await RecalcAsync(c, s, ct, allowDowngrade: true);
        }
    }

    /// <summary>Đổi điểm lấy ưu đãi (trừ điểm theo lô cũ nhất trước)</summary>
    public async Task<RedeemResult> RedeemAsync(int customerId, int points, string? description, int? userId, CancellationToken ct = default)
    {
        var s = await SettingsAsync();
        if (!s.Enabled) return new(false, I18n.T("Chương trình khách hàng thân thiết đang tắt."));
        var c = await _db.Customers.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == customerId, ct);
        if (c == null) return new(false, I18n.T("Không tìm thấy khách hàng."));
        if (points < Math.Max(1, s.MinRedeem)) return new(false, I18n.T("Mỗi lần đổi tối thiểu {0} điểm.", Math.Max(1, s.MinRedeem)));
        if (points > c.LoyaltyPoints) return new(false, I18n.T("Khách hàng chỉ còn {0} điểm.", c.LoyaltyPoints));
        await ConsumeAsync(customerId, points, ct);
        _db.LoyaltyTransactions.Add(new LoyaltyTransaction
        {
            CustomerId = customerId, Type = LoyaltyTxType.Redeem, Points = -points, Description = string.IsNullOrWhiteSpace(description) ? I18n.T("Đổi điểm") : description.Trim(),
            CreatedById = userId, CreatedAt = DateTime.Now
        });
        await _db.SaveChangesAsync(ct);
        await RecalcAsync(c, s, ct);
        return new(true, null, points * s.PointValue);
    }

    // ================== Đổi điểm lấy voucher ==================

    /// <summary>Các chương trình khuyến mãi đang chạy có thể đổi bằng điểm, kèm lý do nếu khách chưa đổi được</summary>
    public async Task<List<VoucherOffer>> VoucherOffersAsync(Customer c, CancellationToken ct = default)
    {
        var s = await SettingsAsync();
        var today = DateTime.Today;
        var promos = await _db.Promotions.AsNoTracking()
            .Where(p => p.PointsCost > 0 && p.IsActive && p.StartDate <= today && (p.EndDate == null || p.EndDate >= today))
            .OrderBy(p => p.PointsCost).ThenBy(p => p.Name).ToListAsync(ct);
        var list = new List<VoucherOffer>();
        foreach (var p in promos) list.Add(new(p, await OfferErrorAsync(s, c, p, ct)));
        return list;
    }

    private async Task<string?> OfferErrorAsync(LoyaltySettings s, Customer c, Promotion p, CancellationToken ct)
    {
        if (!s.Enabled) return I18n.T("Chương trình khách hàng thân thiết đang tắt.");
        if (!Eligible(c.Type) || c.AnonymizedAt != null) return I18n.T("Chỉ khách hàng / đối tác mới đổi được điểm.");
        if (p.PointsCost is not > 0 || !p.IsRunning(DateTime.Today)) return I18n.T("Chương trình không còn đổi được bằng điểm.");
        if (p.UsageLimit is int limit && await _db.VoucherRedemptions.CountAsync(r => r.Voucher!.PromotionId == p.Id, ct) >= limit)
            return I18n.T("Chương trình khuyến mãi đã hết lượt dùng.");
        // Mỗi khách chỉ giữ tối đa số voucher bằng số lượt được dùng của chương trình
        if (p.PerCustomerLimit > 0 && await _db.Vouchers.CountAsync(v => v.PromotionId == p.Id && v.CustomerId == c.Id && !v.IsRevoked, ct) >= p.PerCustomerLimit)
            return I18n.T("Đã có tối đa {0} voucher của chương trình này.", p.PerCustomerLimit);
        if (c.LoyaltyPoints < p.PointsCost) return I18n.T("Cần {0} điểm, hiện có {1} điểm.", p.PointsCost.Value.ToString("N0"), c.LoyaltyPoints.ToString("N0"));
        return null;
    }

    /// <summary>
    /// Đổi điểm lấy một voucher cá nhân (trừ điểm theo lô sắp hết hạn trước). Khoá theo khách hàng trong giao dịch để hai lần bấm cùng lúc
    /// không trừ quá số dư. fromPortal: khách tự đổi trên cổng khách hàng → báo người phụ trách.
    /// </summary>
    public async Task<VoucherRedeemResult> RedeemVoucherAsync(int customerId, int promotionId, int? userId, bool fromPortal = false, CancellationToken ct = default)
    {
        var s = await SettingsAsync();
        if (fromPortal && !s.PortalRedeem) return new(false, I18n.T("Chưa mở đổi điểm trên cổng khách hàng."), null);
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlInterpolatedAsync($"EXEC sp_getapplock @Resource = {"crm-loyalty:" + customerId}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000", ct);
        var c = await _db.Customers.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == customerId, ct);
        if (c == null) return new(false, I18n.T("Không tìm thấy khách hàng."), null);
        await _db.Entry(c).ReloadAsync(ct);
        var p = await _db.Promotions.FirstOrDefaultAsync(x => x.Id == promotionId, ct);
        if (p == null) return new(false, I18n.T("Chương trình không còn đổi được bằng điểm."), null);
        var error = await OfferErrorAsync(s, c, p, ct);
        if (error != null) return new(false, error, null);
        var cost = p.PointsCost!.Value;
        await ConsumeAsync(c.Id, cost, ct);
        var v = await _vouchers.IssueAsync(p, c.Id, userId, ct: ct);
        v.PointsSpent = cost;
        await _db.SaveChangesAsync(ct);
        _db.LoyaltyTransactions.Add(new LoyaltyTransaction
        {
            CustomerId = c.Id, Type = LoyaltyTxType.Redeem, Points = -cost, VoucherId = v.Id,
            Description = Cut(I18n.T("Đổi voucher {0} – {1}", v.Code, p.Name) + (fromPortal ? " " + I18n.T("(khách tự đổi trên cổng)") : "")), CreatedById = userId, CreatedAt = DateTime.Now
        });
        if (fromPortal && c.OwnerId.HasValue)
            _notify.Add(c.OwnerId, "loyalty", I18n.T("{0} đổi {1} điểm lấy voucher {2} ({3}) trên cổng khách hàng", c.Name, cost, v.Code, VoucherService.Describe(p)), $"/Loyalty/Customer/{c.Id}");
        await _db.SaveChangesAsync(ct);
        await RecalcAsync(c, s, ct);
        await tx.CommitAsync(ct);
        return new(true, null, v);
    }

    /// <summary>Hoàn điểm cho voucher đổi bằng điểm bị thu hồi khi chưa áp vào chứng từ nào. Trả về số điểm đã hoàn (chưa lưu thì lưu luôn).</summary>
    public async Task<int> RefundVoucherAsync(Voucher v, int? userId, CancellationToken ct = default)
    {
        if (v.PointsSpent <= 0 || v.CustomerId is not int cid) return 0;
        if (await _db.VoucherRedemptions.AnyAsync(r => r.VoucherId == v.Id, ct)) return 0;
        if (await _db.LoyaltyTransactions.AnyAsync(t => t.VoucherId == v.Id && t.Type == LoyaltyTxType.Refund, ct)) return 0;
        var c = await _db.Customers.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == cid, ct);
        if (c == null) return 0;
        var s = await SettingsAsync();
        _db.LoyaltyTransactions.Add(new LoyaltyTransaction
        {
            CustomerId = cid, Type = LoyaltyTxType.Refund, Points = v.PointsSpent, Remaining = v.PointsSpent, VoucherId = v.Id,
            ExpiresAt = s.ExpiryMonths > 0 ? DateTime.Today.AddMonths(s.ExpiryMonths) : null,
            Description = Cut(I18n.T("Hoàn điểm do thu hồi voucher {0}", v.Code)), CreatedById = userId, CreatedAt = DateTime.Now
        });
        await _db.SaveChangesAsync(ct);
        await RecalcAsync(c, s, ct);
        return v.PointsSpent;
    }

    private static string Cut(string text) => text.Length <= 500 ? text : text[..500];

    /// <summary>Điều chỉnh thủ công (thưởng thêm / trừ do sai sót). Điểm cộng thêm có hạn dùng như điểm tích.</summary>
    public async Task<RedeemResult> AdjustAsync(int customerId, int points, string reason, int? userId, CancellationToken ct = default)
    {
        if (points == 0) return new(false, I18n.T("Số điểm điều chỉnh phải khác 0."));
        if (string.IsNullOrWhiteSpace(reason)) return new(false, I18n.T("Vui lòng nhập lý do điều chỉnh."));
        var s = await SettingsAsync();
        var c = await _db.Customers.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == customerId, ct);
        if (c == null) return new(false, I18n.T("Không tìm thấy khách hàng."));
        if (points < 0)
        {
            if (-points > c.LoyaltyPoints) return new(false, I18n.T("Khách hàng chỉ còn {0} điểm.", c.LoyaltyPoints));
            await ConsumeAsync(customerId, -points, ct);
        }
        _db.LoyaltyTransactions.Add(new LoyaltyTransaction
        {
            CustomerId = customerId, Type = LoyaltyTxType.Adjust, Points = points, Remaining = Math.Max(0, points),
            ExpiresAt = points > 0 && s.ExpiryMonths > 0 ? DateTime.Today.AddMonths(s.ExpiryMonths) : null,
            Description = reason.Trim(), CreatedById = userId, CreatedAt = DateTime.Now
        });
        await _db.SaveChangesAsync(ct);
        await RecalcAsync(c, s, ct, allowDowngrade: points < 0);
        return new(true);
    }

    /// <summary>
    /// Hoàn tiền cho khách → thu hồi điểm đã tích tương ứng: theo tỷ lệ tiền hoàn / số đã thu của hoá đơn (có hoá đơn),
    /// hoặc quy đổi số tiền hoàn ra điểm theo cấu hình. Không trừ quá số dư hiện có. Trả về số điểm đã thu hồi.
    /// </summary>
    public async Task<int> ReverseForRefundAsync(int customerId, int? invoiceId, decimal amount, string refundNumber, int? userId, CancellationToken ct = default)
    {
        var s = await SettingsAsync();
        if (!s.Enabled || amount <= 0) return 0;
        int pts;
        if (invoiceId is int iid)
        {
            var payments = await _db.Payments.IgnoreQueryFilters().Where(p => p.InvoiceId == iid).Select(p => new { p.Id, p.Amount }).ToListAsync(ct);
            var ids = payments.Select(p => p.Id).ToList();
            var earned = await _db.LoyaltyTransactions.Where(t => t.PaymentId != null && ids.Contains(t.PaymentId.Value) && t.Type == LoyaltyTxType.Earn && !t.Reversed)
                .SumAsync(t => (int?)t.Points, ct) ?? 0;
            var paid = payments.Sum(p => p.Amount);
            pts = paid > 0 ? (int)Math.Floor(earned * Math.Min(1m, amount / paid)) : 0;
        }
        else pts = PointsFor(s, amount, 1);
        var balance = await _db.Customers.IgnoreQueryFilters().Where(c => c.Id == customerId).Select(c => c.LoyaltyPoints).FirstOrDefaultAsync(ct);
        pts = Math.Min(pts, balance);
        if (pts <= 0) return 0;
        var r = await AdjustAsync(customerId, -pts, I18n.T("Thu hồi điểm do hoàn tiền {0}", refundNumber), userId, ct);
        return r.Ok ? pts : 0;
    }

    private async Task ConsumeAsync(int customerId, int points, CancellationToken ct)
    {
        var lots = await _db.LoyaltyTransactions.Where(t => t.CustomerId == customerId && t.Remaining > 0)
            .OrderBy(t => t.ExpiresAt == null).ThenBy(t => t.ExpiresAt).ThenBy(t => t.Id).ToListAsync(ct);
        foreach (var lot in lots)
        {
            if (points <= 0) break;
            var take = Math.Min(points, lot.Remaining);
            lot.Remaining -= take; points -= take;
        }
    }

    /// <summary>Cho hết hạn các lô điểm quá hạn; trả về tổng số điểm đã hết hạn</summary>
    public async Task<int> ExpireAsync(CancellationToken ct = default)
    {
        var today = DateTime.Today;
        var lots = await _db.LoyaltyTransactions.Where(t => t.Remaining > 0 && t.ExpiresAt != null && t.ExpiresAt < today).ToListAsync(ct);
        if (lots.Count == 0) return 0;
        var total = 0;
        foreach (var lot in lots)
        {
            total += lot.Remaining;
            _db.LoyaltyTransactions.Add(new LoyaltyTransaction
            {
                CustomerId = lot.CustomerId, Type = LoyaltyTxType.Expire, Points = -lot.Remaining,
                Description = I18n.T("Hết hạn điểm tích ngày {0}", lot.CreatedAt.ToString("dd/MM/yyyy")), CreatedAt = DateTime.Now
            });
            lot.Remaining = 0;
        }
        await _db.SaveChangesAsync(ct);
        var s = await SettingsAsync();
        foreach (var id in lots.Select(l => l.CustomerId).Distinct())
        {
            var c = await _db.Customers.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (c != null) await RecalcAsync(c, s, ct);
        }
        return total;
    }

    /// <summary>Tính lại số dư, tổng điểm tích lũy và hạng của khách từ sổ điểm. Hạng chỉ tăng, trừ khi điểm bị thu hồi / trừ.</summary>
    public async Task RecalcAsync(Customer c, LoyaltySettings s, CancellationToken ct = default, bool allowDowngrade = false)
    {
        var tx = await _db.LoyaltyTransactions.Where(t => t.CustomerId == c.Id).Select(t => new { t.Type, t.Points, t.Remaining, t.Reversed }).ToListAsync(ct);
        var balance = tx.Sum(t => t.Remaining);
        var lifetime = tx.Where(t => !t.Reversed && (t.Type == LoyaltyTxType.Earn || (t.Type == LoyaltyTxType.Adjust && t.Points > 0))).Sum(t => t.Points)
            + tx.Where(t => t.Type == LoyaltyTxType.Adjust && t.Points < 0).Sum(t => t.Points);
        lifetime = Math.Max(0, lifetime);
        var oldTier = s.TierById(c.LoyaltyTierId);
        var newTier = s.TierFor(lifetime);
        if (!allowDowngrade && oldTier != null && newTier != null && newTier.MinPoints < oldTier.MinPoints) newTier = oldTier;
        c.LoyaltyPoints = balance; c.LoyaltyLifetime = lifetime; c.LoyaltyTierId = newTier?.Id;
        if (newTier != null && oldTier != null && newTier.MinPoints > oldTier.MinPoints && c.OwnerId.HasValue)
            _notify.Add(c.OwnerId, "loyalty", I18n.T("{0} đạt hạng {1} (tích lũy {2} điểm)", c.Name, newTier.Label, lifetime), $"/Loyalty/Customer/{c.Id}", key: $"loyalty-tier:{c.Id}:{newTier.Id}");
        var suppress = _db.SuppressAudit; _db.SuppressAudit = true;
        await _db.SaveChangesAsync(ct);
        _db.SuppressAudit = suppress;
    }

    /// <summary>Tích điểm bù cho các phiếu thu chưa có điểm (lịch sử trước khi bật chương trình) rồi tính lại mọi khách. Trả về (số phiếu, số điểm).</summary>
    public async Task<(int Payments, int Points)> BackfillAsync(CancellationToken ct = default)
    {
        var s = await SettingsAsync();
        if (!s.Enabled) return (0, 0);
        var done = (await _db.LoyaltyTransactions.Where(t => t.PaymentId != null && t.Type == LoyaltyTxType.Earn).Select(t => t.PaymentId!.Value).ToListAsync(ct)).ToHashSet();
        var customers = await _db.Customers.IgnoreQueryFilters().ToDictionaryAsync(c => c.Id, ct);
        var running = customers.ToDictionary(c => c.Key, c => c.Value.LoyaltyLifetime);
        var payments = await _db.Payments.IgnoreQueryFilters().Where(p => p.CustomerId != null).OrderBy(p => p.PaymentDate).ThenBy(p => p.Id).ToListAsync(ct);
        int n = 0, total = 0; var today = DateTime.Today;
        foreach (var p in payments.Where(p => !done.Contains(p.Id)))
        {
            if (!customers.TryGetValue(p.CustomerId!.Value, out var c) || !Eligible(c.Type)) continue;
            var pts = PointsFor(s, p.Amount, s.TierFor(running[c.Id])?.EarnMultiplier ?? 1);
            if (pts <= 0) continue;
            var expires = s.ExpiryMonths > 0 ? p.PaymentDate.Date.AddMonths(s.ExpiryMonths) : (DateTime?)null;
            var expired = expires.HasValue && expires.Value < today;
            _db.LoyaltyTransactions.Add(new LoyaltyTransaction
            {
                CustomerId = c.Id, Type = LoyaltyTxType.Earn, Points = pts, Remaining = expired ? 0 : pts, ExpiresAt = expires, PaymentId = p.Id,
                Description = I18n.T("Thanh toán {0}: {1}", p.Number, p.Amount.ToMoney()), CreatedById = p.OwnerId, CreatedAt = p.PaymentDate.Date
            });
            if (expired)
                _db.LoyaltyTransactions.Add(new LoyaltyTransaction
                {
                    CustomerId = c.Id, Type = LoyaltyTxType.Expire, Points = -pts, Description = I18n.T("Hết hạn điểm tích ngày {0}", p.PaymentDate.ToString("dd/MM/yyyy")), CreatedAt = expires!.Value
                });
            running[c.Id] += pts; n++; total += pts;
        }
        await _db.SaveChangesAsync(ct);
        foreach (var c in customers.Values.Where(c => Eligible(c.Type)))
            if (running[c.Id] != c.LoyaltyLifetime || c.LoyaltyTierId == null) await RecalcAsync(c, s, ct, allowDowngrade: true);
        return (n, total);
    }
}

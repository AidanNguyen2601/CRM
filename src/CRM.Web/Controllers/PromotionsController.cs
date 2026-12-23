using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

public record PromotionStats(int Issued, int Used, int Reserved, decimal Discount);

public class PromotionFormViewModel
{
    public Promotion Promotion { get; set; } = new();
    /// <summary>Mã chung dùng cho mọi khách (tuỳ chọn), vd. TET2027</summary>
    public string? PublicCode { get; set; }
}

/// <summary>Chương trình khuyến mãi & voucher: tạo chương trình, mã chung, phát mã cá nhân, theo dõi lượt dùng</summary>
[Authorize(Roles = AppRoles.ManagerGroup)]
public class PromotionsController : CrmControllerBase
{
    private readonly VoucherService _vouchers;
    private readonly LoyaltyService _loyalty;
    public PromotionsController(CrmDbContext db, VoucherService vouchers, LoyaltyService loyalty) : base(db) { _vouchers = vouchers; _loyalty = loyalty; }

    private async Task<Dictionary<int, PromotionStats>> StatsAsync(IReadOnlyCollection<int> ids)
    {
        var issued = await Db.Vouchers.Where(v => ids.Contains(v.PromotionId)).GroupBy(v => v.PromotionId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        var red = await Db.VoucherRedemptions.Where(r => ids.Contains(r.Voucher!.PromotionId)).GroupBy(r => new { r.Voucher!.PromotionId, r.Status })
            .Select(g => new { g.Key.PromotionId, g.Key.Status, N = g.Count(), A = g.Sum(r => r.Amount) }).ToListAsync();
        return ids.ToDictionary(id => id, id => new PromotionStats(issued.GetValueOrDefault(id),
            red.Where(r => r.PromotionId == id && r.Status == RedemptionStatus.Used).Sum(r => r.N),
            red.Where(r => r.PromotionId == id && r.Status == RedemptionStatus.Reserved).Sum(r => r.N),
            red.Where(r => r.PromotionId == id && r.Status == RedemptionStatus.Used).Sum(r => r.A)));
    }

    public async Task<IActionResult> Index()
    {
        var list = await Db.Promotions.AsNoTracking().OrderByDescending(p => p.IsActive).ThenByDescending(p => p.StartDate).ToListAsync();
        ViewBag.Stats = await StatsAsync(list.Select(p => p.Id).ToList());
        ViewBag.Codes = await Db.Vouchers.Where(v => v.CustomerId == null && !v.IsRevoked).GroupBy(v => v.PromotionId).Select(g => new { g.Key, Code = g.Min(v => v.Code) }).ToDictionaryAsync(x => x.Key, x => x.Code);
        return View(list);
    }

    public IActionResult Create() => View("Form", new PromotionFormViewModel());

    public async Task<IActionResult> Edit(int id)
    {
        var p = await Db.Promotions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (p == null) return NotFound();
        var code = await Db.Vouchers.Where(v => v.PromotionId == id && v.CustomerId == null && !v.IsRevoked).Select(v => v.Code).FirstOrDefaultAsync();
        return View("Form", new PromotionFormViewModel { Promotion = p, PublicCode = code });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(PromotionFormViewModel vm)
    {
        var m = vm.Promotion;
        var code = VoucherService.Normalize(vm.PublicCode);
        if (m.Kind == DiscountKind.Percent && (m.Value <= 0 || m.Value > 100)) ModelState.AddModelError("Promotion.Value", I18n.T("Mức giảm theo % phải từ 0 đến 100."));
        if (m.Kind == DiscountKind.Amount && m.Value <= 0) ModelState.AddModelError("Promotion.Value", I18n.T("Số tiền giảm phải lớn hơn 0."));
        if (m.EndDate.HasValue && m.EndDate < m.StartDate) ModelState.AddModelError("Promotion.EndDate", I18n.T("Ngày kết thúc phải sau ngày bắt đầu."));
        if (code.Length > 0 && (code.Length > 30 || !code.All(ch => char.IsLetterOrDigit(ch) || ch == '-'))) ModelState.AddModelError(nameof(vm.PublicCode), I18n.T("Mã chỉ gồm chữ, số và dấu gạch ngang, tối đa 30 ký tự."));
        var existingPublic = m.Id == 0 ? null : await Db.Vouchers.FirstOrDefaultAsync(v => v.PromotionId == m.Id && v.CustomerId == null && !v.IsRevoked);
        if (code.Length > 0 && code != existingPublic?.Code && await Db.Vouchers.AnyAsync(v => v.Code == code)) ModelState.AddModelError(nameof(vm.PublicCode), I18n.T("Mã voucher đã tồn tại."));
        if (!ModelState.IsValid) return View("Form", vm);

        Promotion p;
        if (m.Id == 0) { p = new Promotion { CreatedById = CurrentUserId, CreatedAt = DateTime.Now }; Db.Promotions.Add(p); }
        else p = await Db.Promotions.FindAsync(m.Id) ?? throw new InvalidOperationException();
        p.Name = m.Name.Trim(); p.Description = m.Description; p.Kind = m.Kind; p.Value = m.Value;
        p.MaxDiscount = m.Kind == DiscountKind.Percent ? Math.Max(0, m.MaxDiscount) : 0; p.MinOrder = Math.Max(0, m.MinOrder);
        p.StartDate = m.StartDate.Date; p.EndDate = m.EndDate?.Date; p.UsageLimit = m.UsageLimit is > 0 ? m.UsageLimit : null;
        p.PerCustomerLimit = Math.Clamp(m.PerCustomerLimit, 0, 1000); p.ValidDays = Math.Clamp(m.ValidDays, 1, 3650); p.IsActive = m.IsActive;
        p.PointsCost = m.PointsCost is > 0 ? Math.Min(m.PointsCost.Value, 1_000_000) : null;
        await Db.SaveChangesAsync();
        // Mã chung: đổi mã thì thu hồi mã cũ (giữ lịch sử lượt dùng)
        if (existingPublic != null && existingPublic.Code != code) existingPublic.IsRevoked = true;
        if (code.Length > 0 && existingPublic?.Code != code)
            Db.Vouchers.Add(new Voucher { PromotionId = p.Id, Code = code, ExpiresAt = p.EndDate, CreatedById = CurrentUserId, IssuedAt = DateTime.Now });
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã lưu chương trình khuyến mãi {0}.", p.Name);
        return RedirectToAction(nameof(Details), new { id = p.Id });
    }

    public async Task<IActionResult> Details(int id, string? status)
    {
        var p = await Db.Promotions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (p == null) return NotFound();
        ViewBag.Stats = (await StatsAsync(new[] { id }))[id];
        var q = Db.Vouchers.Include(v => v.Customer).AsNoTracking().Where(v => v.PromotionId == id);
        var used = Db.VoucherRedemptions.Where(r => r.Status == RedemptionStatus.Used).Select(r => r.VoucherId);
        q = status switch
        {
            "used" => q.Where(v => used.Contains(v.Id)),
            "unused" => q.Where(v => !v.IsRevoked && !used.Contains(v.Id)),
            "revoked" => q.Where(v => v.IsRevoked),
            _ => q
        };
        ViewBag.Status = status;
        var vouchers = await q.OrderByDescending(v => v.Id).Take(500).ToListAsync();
        var ids = vouchers.Select(v => v.Id).ToList();
        ViewBag.Redemptions = (await Db.VoucherRedemptions.AsNoTracking().Where(r => ids.Contains(r.VoucherId)).ToListAsync()).ToLookup(r => r.VoucherId);
        ViewBag.Vouchers = vouchers;
        ViewBag.RfmCounts = await Db.Customers.VisibleTo(User, Db).Where(c => c.RfmSegment != null && c.AnonymizedAt == null).GroupBy(c => c.RfmSegment!.Value)
            .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        return View(p);
    }

    /// <summary>Phát voucher cá nhân: cho một khách hàng hoặc cả một nhóm RFM (mỗi khách một mã)</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Issue(int id, int? customerId, RfmSegment? segment, string? prefix)
    {
        var p = await Db.Promotions.FindAsync(id);
        if (p == null) return NotFound();
        if (!p.IsRunning(DateTime.Today)) { TempData["Error"] = I18n.T("Chương trình chưa bắt đầu, đã kết thúc hoặc đang tạm dừng."); return RedirectToAction(nameof(Details), new { id }); }
        var targets = customerId.HasValue
            ? await Db.Customers.VisibleTo(User, Db).Where(c => c.Id == customerId && c.AnonymizedAt == null).Select(c => c.Id).ToListAsync()
            : segment.HasValue ? await Db.Customers.VisibleTo(User, Db).Where(c => c.RfmSegment == segment && c.AnonymizedAt == null && c.Type != CustomerType.Inactive).Select(c => c.Id).ToListAsync()
            : new List<int>();
        if (targets.Count == 0) { TempData["Error"] = I18n.T("Chọn khách hàng hoặc nhóm khách để phát voucher."); return RedirectToAction(nameof(Details), new { id }); }
        if (targets.Count > 2000) { TempData["Error"] = I18n.T("Mỗi lần phát tối đa 2.000 voucher."); return RedirectToAction(nameof(Details), new { id }); }
        foreach (var cid in targets) await _vouchers.IssueAsync(p, cid, CurrentUserId, prefix: prefix);
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã phát {0} voucher cá nhân.", targets.Count);
        return RedirectToAction(nameof(Details), new { id, status = "unused" });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Revoke(int id, int voucherId)
    {
        var v = await Db.Vouchers.FirstOrDefaultAsync(x => x.Id == voucherId && x.PromotionId == id);
        if (v == null) return NotFound();
        v.IsRevoked = true;
        await Db.SaveChangesAsync();
        var refunded = await _loyalty.RefundVoucherAsync(v, CurrentUserId);
        TempData["Success"] = refunded > 0 ? I18n.T("Đã thu hồi mã {0} và hoàn {1} điểm cho khách.", v.Code, refunded)
            : v.PointsSpent > 0 ? I18n.T("Đã thu hồi mã {0}. Mã đã được áp vào báo giá / hoá đơn nên không hoàn điểm.", v.Code)
            : I18n.T("Đã thu hồi mã {0}.", v.Code);
        return RedirectToAction(nameof(Details), new { id });
    }

    public async Task<IActionResult> CustomerSearch(string? q)
    {
        q = q?.Trim();
        if (string.IsNullOrEmpty(q) || q.Length < 2) return Json(Array.Empty<object>());
        var list = await Db.Customers.VisibleTo(User, Db).Where(c => c.AnonymizedAt == null && (c.Name.Contains(q) || c.Code.Contains(q) || (c.Phone != null && c.Phone.Contains(q))))
            .OrderBy(c => c.Name).Take(10).Select(c => new { id = c.Id, name = c.Name, sub = c.Code }).ToListAsync();
        return Json(list);
    }
}

using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

/// <summary>Chương trình giới thiệu: khách được giới thiệu, doanh thu mang lại, phần thưởng đã trao, cấu hình thưởng</summary>
public class ReferralsController : CrmControllerBase
{
    private readonly ReferralService _svc;
    private readonly SettingsStore _settings;
    public ReferralsController(CrmDbContext db, ReferralService svc, SettingsStore settings) : base(db) { _svc = svc; _settings = settings; }

    public record ReferralRow(int ReferredId, string ReferredCode, string ReferredName, DateTime CreatedAt, int ReferrerId, string ReferrerName, decimal Paid, ReferralReward? Reward);

    public async Task<IActionResult> Index()
    {
        var referred = await Db.Customers.VisibleTo(User, Db).AsNoTracking().Where(c => c.ReferredById != null)
            .Select(c => new { c.Id, c.Code, c.Name, c.CreatedAt, ReferrerId = c.ReferredById!.Value }).ToListAsync();
        var ids = referred.Select(r => r.Id).ToList();
        var refIds = referred.Select(r => r.ReferrerId).Distinct().ToList();
        var names = await Db.Customers.IgnoreQueryFilters().AsNoTracking().Where(c => refIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name);
        var paid = await Db.Payments.IgnoreQueryFilters().Where(p => p.CustomerId != null && ids.Contains(p.CustomerId.Value))
            .GroupBy(p => p.CustomerId!.Value).Select(g => new { g.Key, A = g.Sum(p => p.Amount) }).ToDictionaryAsync(x => x.Key, x => x.A);
        var rewards = await Db.ReferralRewards.AsNoTracking().Where(r => ids.Contains(r.ReferredId)).ToDictionaryAsync(r => r.ReferredId);
        var rows = referred.Select(r => new ReferralRow(r.Id, r.Code, r.Name, r.CreatedAt, r.ReferrerId, names.GetValueOrDefault(r.ReferrerId, ""), paid.GetValueOrDefault(r.Id), rewards.GetValueOrDefault(r.Id)))
            .OrderByDescending(r => r.CreatedAt).ToList();
        ViewBag.Top = rows.GroupBy(r => (r.ReferrerId, r.ReferrerName)).Select(g => (g.Key.ReferrerId, g.Key.ReferrerName, Count: g.Count(), Paying: g.Count(x => x.Paid > 0), Revenue: g.Sum(x => x.Paid)))
            .OrderByDescending(x => x.Revenue).ThenByDescending(x => x.Count).Take(10).ToList();
        var s = await _svc.SettingsAsync();
        ViewBag.Settings = s;
        var promoIds = new[] { s.RewardPromotionId, s.WelcomePromotionId }.Where(x => x.HasValue).Select(x => x!.Value).ToList();
        ViewBag.Promotions = await Db.Promotions.AsNoTracking().Where(p => p.IsActive || promoIds.Contains(p.Id)).OrderBy(p => p.Name).Select(p => new { p.Id, p.Name }).ToDictionaryAsync(p => p.Id, p => p.Name);
        return View(rows);
    }

    [Authorize(Roles = AppRoles.ManagerGroup)]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSettings(ReferralSettings model)
    {
        model.RewardPoints = Math.Clamp(model.RewardPoints, 0, 100_000);
        model.MinPayment = Math.Max(0, model.MinPayment);
        if (model.RewardPromotionId is int a && !await Db.Promotions.AnyAsync(p => p.Id == a)) model.RewardPromotionId = null;
        if (model.WelcomePromotionId is int b && !await Db.Promotions.AnyAsync(p => p.Id == b)) model.WelcomePromotionId = null;
        await _settings.SaveAsync(ReferralSettings.Key, model);
        TempData["Success"] = I18n.T("Đã lưu cấu hình chương trình giới thiệu.");
        return RedirectToAction(nameof(Index));
    }
}

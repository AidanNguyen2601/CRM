using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

/// <summary>Lịch chăm sóc định kỳ: khách quá hạn / sắp đến hạn liên hệ theo chu kỳ, ghi nhận liên hệ nhanh, cấu hình chu kỳ</summary>
public class CareController : CrmControllerBase
{
    private readonly CareService _svc;
    private readonly SettingsStore _settings;
    public CareController(CrmDbContext db, CareService svc, SettingsStore settings) : base(db) { _svc = svc; _settings = settings; }

    /// <summary>filter: overdue (quá hạn), soon (đến hạn trong 7 ngày), all</summary>
    public async Task<IActionResult> Index(string filter = "overdue", int? ownerId = null, string? q = null)
    {
        var today = DateTime.Today;
        var customers = Db.Customers.VisibleTo(User, Db);
        if (ownerId.HasValue && User.SeesAll()) customers = customers.Where(c => c.OwnerId == ownerId);
        if (!string.IsNullOrWhiteSpace(q)) { q = q.Trim(); customers = customers.Where(c => c.Name.Contains(q) || c.Code.Contains(q)); }
        var rows = await _svc.ComputeAsync(customers);
        ViewBag.Counts = new Dictionary<string, int>
        {
            ["overdue"] = rows.Count(r => r.Due < today), ["soon"] = rows.Count(r => r.Due >= today && r.Due <= today.AddDays(7)), ["all"] = rows.Count
        };
        ViewBag.Filter = filter; ViewBag.OwnerId = ownerId; ViewBag.Q = q;
        var settings = await _svc.SettingsAsync();
        ViewBag.Settings = settings;
        ViewBag.Tiers = (await HttpContext.RequestServices.GetRequiredService<LoyaltyService>().SettingsAsync()).Ordered.ToList();
        if (User.SeesAll())
            ViewBag.Owners = new SelectList(await Db.UsersInScope.Where(u => u.IsActive).OrderBy(u => u.FullName).Select(u => new { u.Id, u.FullName }).ToListAsync(), "Id", "FullName", ownerId);
        var list = filter switch
        {
            "soon" => rows.Where(r => r.Due >= today && r.Due <= today.AddDays(7)),
            "all" => rows,
            _ => rows.Where(r => r.Due < today)
        };
        return View(list.OrderBy(r => r.Due).ThenBy(r => r.Name).Take(500).ToList());
    }

    /// <summary>Ghi nhận đã liên hệ khách (cuộc gọi / gặp / email) – tính lại hạn chăm sóc kế tiếp</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> LogContact(int customerId, ActivityType type, string? note, string? returnUrl)
    {
        if (!await Db.Customers.VisibleTo(User, Db).AnyAsync(c => c.Id == customerId)) return NotAllowed();
        await _svc.LogContactAsync(customerId, type, note, CurrentUserId);
        TempData["Success"] = I18n.T("Đã ghi nhận liên hệ khách hàng.");
        return Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl) : RedirectToAction(nameof(Index));
    }

    [Authorize(Roles = AppRoles.ManagerGroup)]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSettings(bool enabled, int defaultDays, bool autoTask, int leadDays, int maxOpen, string[] ruleName, string[] ruleTier, string[] ruleRfm, int[] ruleDays)
    {
        var s = new CareSettings { Enabled = enabled, DefaultDays = Math.Clamp(defaultDays, 0, 365), AutoTask = autoTask, LeadDays = Math.Clamp(leadDays, 0, 30), MaxOpenPerOwner = Math.Clamp(maxOpen, 0, 200), Rules = new() };
        for (var i = 0; i < ruleDays.Length; i++)
        {
            var tier = i < ruleTier.Length && int.TryParse(ruleTier[i], out var t) ? t : (int?)null;
            var rfm = i < ruleRfm.Length && Enum.TryParse<RfmSegment>(ruleRfm[i], out var r) ? r : (RfmSegment?)null;
            if (ruleDays[i] <= 0 || (tier == null && rfm == null)) continue;
            s.Rules.Add(new CareRule { Name = i < ruleName.Length ? ruleName[i]?.Trim() : null, TierId = tier, Rfm = rfm, Days = Math.Clamp(ruleDays[i], 1, 365) });
        }
        await _settings.SaveAsync(CareSettings.Key, s);
        TempData["Success"] = I18n.T("Đã lưu cấu hình chăm sóc định kỳ.");
        return RedirectToAction(nameof(Index));
    }
}

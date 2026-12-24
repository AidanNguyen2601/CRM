using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CRM.Web.Controllers;

/// <summary>Dự báo dòng tiền 13 tuần / 6 tháng: phải thu, phải trả, chi cố định, khoản nhập tay; cảnh báo thiếu tiền</summary>
[Authorize(Roles = AppRoles.ManagerGroup)]
public class CashFlowController : CrmControllerBase
{
    private readonly CashFlowService _svc;
    public CashFlowController(CrmDbContext db, CashFlowService svc) : base(db) => _svc = svc;

    public async Task<IActionResult> Index(string view = "week", string? cat = null)
    {
        ViewBag.View = view == "month" ? "month" : "week";
        ViewBag.Cat = cat;
        return View(await _svc.BuildAsync(view == "month"));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSettings(decimal cashBalance, DateTime? asOf, int overdueCollectPct, bool includeOrders, bool includePipeline, bool alertEnabled, int alertWeeks,
        string[] fixedName, decimal[] fixedAmount, int[] fixedDay, string[] manualName, decimal[] manualAmount, DateTime?[] manualDate, string[] manualDir, string? view)
    {
        if (asOf > DateTime.Today) asOf = DateTime.Today;
        var s = new CashFlowSettings
        {
            CashBalance = Math.Round(cashBalance, 0), AsOf = asOf?.Date ?? DateTime.Today, OverdueCollectPct = Math.Clamp(overdueCollectPct, 0, 100),
            IncludeOrders = includeOrders, IncludePipeline = includePipeline, AlertEnabled = alertEnabled, AlertWeeks = Math.Clamp(alertWeeks, 1, 13)
        };
        for (var i = 0; i < fixedAmount.Length; i++)
            if (fixedAmount[i] > 0)
                s.FixedCosts.Add(new CashFixedCost { Name = Clip(i < fixedName.Length ? fixedName[i] : null), Amount = Math.Round(fixedAmount[i], 0), Day = Math.Clamp(i < fixedDay.Length ? fixedDay[i] : 1, 1, 28) });
        for (var i = 0; i < manualAmount.Length; i++)
            if (manualAmount[i] > 0 && i < manualDate.Length && manualDate[i].HasValue)
                s.Manual.Add(new CashManualItem { Name = Clip(i < manualName.Length ? manualName[i] : null), Amount = Math.Round(manualAmount[i], 0), Date = manualDate[i]!.Value.Date,
                    IsInflow = i < manualDir.Length && manualDir[i] == "in" });
        s.Manual = s.Manual.Where(m => m.Date >= DateTime.Today.AddYears(-1)).OrderBy(m => m.Date).Take(100).ToList();
        await HttpContext.RequestServices.GetRequiredService<SettingsStore>().SaveAsync(CashFlowSettings.Key, s);
        TempData["Success"] = I18n.T("Đã lưu số dư và các khoản dự kiến.");
        return RedirectToAction(nameof(Index), new { view });
    }

    private static string? Clip(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length <= 100 ? s.Trim() : s.Trim()[..100];
}

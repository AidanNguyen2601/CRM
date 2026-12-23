using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

public class RfmViewModel
{
    public int WindowMonths { get; set; }
    public DateTime? UpdatedAt { get; set; }
    /// <summary>Nhóm → (số khách, tổng giá trị trong kỳ, số ngày trung bình từ lần mua gần nhất)</summary>
    public Dictionary<RfmSegment, (int Count, decimal Monetary, int AvgRecency)> Summary { get; set; } = new();
    public RfmSegment? Selected { get; set; }
    public List<(Customer Customer, RfmRow Row)> Customers { get; set; } = new();
    public int Total { get; set; }
}

/// <summary>Phân khúc khách hàng RFM: tổng quan theo nhóm, danh sách khách, dùng làm đối tượng chiến dịch / hành trình</summary>
public class RfmController : CrmControllerBase
{
    private readonly RfmService _rfm;
    public RfmController(CrmDbContext db, RfmService rfm) : base(db) => _rfm = rfm;

    public async Task<IActionResult> Index(RfmSegment? segment)
    {
        var s = await _rfm.SettingsAsync();
        // Số liệu tính trực tiếp từ hoá đơn; chỉ hiện khách trong phạm vi người dùng được xem
        var visible = (await Db.Customers.VisibleTo(User, Db).Select(c => c.Id).ToListAsync()).ToHashSet();
        var rows = (await _rfm.ComputeAsync()).Where(r => visible.Contains(r.CustomerId)).ToList();
        var vm = new RfmViewModel
        {
            WindowMonths = s.WindowMonths, Selected = segment, Total = rows.Count,
            UpdatedAt = await Db.Customers.VisibleTo(User, Db).MaxAsync(c => c.RfmUpdatedAt),
            Summary = rows.GroupBy(r => r.Segment).ToDictionary(g => g.Key, g => (g.Count(), g.Sum(x => x.Monetary), (int)Math.Round(g.Average(x => x.RecencyDays))))
        };
        if (segment.HasValue)
        {
            var pick = rows.Where(r => r.Segment == segment).OrderByDescending(r => r.Monetary).Take(300).ToList();
            var ids = pick.Select(r => r.CustomerId).ToList();
            var customers = await Db.Customers.Include(c => c.Owner).AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id);
            vm.Customers = pick.Where(r => customers.ContainsKey(r.CustomerId)).Select(r => (customers[r.CustomerId], r)).ToList();
        }
        return View(vm);
    }

    /// <summary>Tính lại ngay và lưu phân khúc lên khách hàng</summary>
    [Authorize(Roles = AppRoles.ManagerGroup)]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Recalculate(int windowMonths)
    {
        var s = await _rfm.SettingsAsync();
        if (windowMonths is >= 1 and <= 120 && windowMonths != s.WindowMonths)
        {
            s.WindowMonths = windowMonths;
            await HttpContext.RequestServices.GetRequiredService<SettingsStore>().SaveAsync(RfmSettings.Key, s);
        }
        var n = await _rfm.RecalculateAsync();
        TempData["Success"] = I18n.T("Đã tính lại phân khúc RFM ({0} tháng gần nhất): {1} khách hàng đổi nhóm.", s.WindowMonths, n);
        return RedirectToAction(nameof(Index));
    }
}

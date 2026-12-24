using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

/// <summary>Đối thủ cạnh tranh: danh mục, hồ sơ đối thủ, phân tích thắng / thua theo đối thủ</summary>
public class CompetitorsController : CrmControllerBase
{
    private readonly CompetitorService _svc;
    public CompetitorsController(CrmDbContext db, CompetitorService svc) : base(db) => _svc = svc;

    public async Task<IActionResult> Index(DateTime? from, DateTime? to)
    {
        ViewBag.From = from; ViewBag.To = to;
        return View(await _svc.StatsAsync(Db.Opportunities.VisibleTo(User), from, to));
    }

    public async Task<IActionResult> Details(int id, DateTime? from, DateTime? to)
    {
        var c = await Db.Competitors.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (c == null) return NotFound();
        var visible = Db.Opportunities.VisibleTo(User);
        ViewBag.Stat = (await _svc.StatsAsync(visible, from, to)).First(s => s.Id == id);
        ViewBag.Reasons = await _svc.LossReasonsAsync(visible, id);
        ViewBag.Deals = await Db.OpportunityCompetitors.AsNoTracking().Include(x => x.Opportunity).ThenInclude(o => o!.Customer).Include(x => x.Opportunity).ThenInclude(o => o!.Owner)
            .Where(x => x.CompetitorId == id && visible.Select(o => o.Id).Contains(x.OpportunityId))
            .OrderByDescending(x => x.Opportunity!.ClosedAt ?? x.Opportunity.CreatedAt).Take(200).ToListAsync();
        ViewBag.From = from; ViewBag.To = to;
        return View(c);
    }

    public IActionResult Create() => View("Form", new Competitor());

    public async Task<IActionResult> Edit(int id)
    {
        var c = await Db.Competitors.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return c == null ? NotFound() : View("Form", c);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(Competitor model)
    {
        model.Name = (model.Name ?? "").Trim();
        if (await Db.Competitors.AnyAsync(x => x.Name == model.Name && x.Id != model.Id)) ModelState.AddModelError(nameof(model.Name), I18n.T("Đối thủ này đã có trong danh mục."));
        if (!ModelState.IsValid) return View("Form", model);
        Competitor c;
        if (model.Id == 0) { c = new Competitor { CreatedAt = DateTime.Now }; Db.Competitors.Add(c); }
        else c = await Db.Competitors.FindAsync(model.Id) ?? throw new InvalidOperationException();
        c.Name = model.Name; c.Website = model.Website?.Trim(); c.Products = model.Products; c.Strengths = model.Strengths; c.Weaknesses = model.Weaknesses;
        c.Tactics = model.Tactics; c.IsActive = model.IsActive;
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã lưu đối thủ {0}.", c.Name);
        return RedirectToAction(nameof(Details), new { id = c.Id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var c = await Db.Competitors.FindAsync(id);
        if (c == null) return NotFound();
        if (await Db.OpportunityCompetitors.AnyAsync(x => x.CompetitorId == id))
        {
            TempData["Error"] = I18n.T("Đối thủ đã gắn với cơ hội – bỏ chọn Đang theo dõi thay vì xoá để giữ số liệu phân tích.");
            return RedirectToAction(nameof(Details), new { id });
        }
        Db.Competitors.Remove(c);
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã xoá đối thủ {0}.", c.Name);
        return RedirectToAction(nameof(Index));
    }
}

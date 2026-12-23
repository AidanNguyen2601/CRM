using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

/// <summary>Gợi ý bán thêm / bán chéo và khách quá chu kỳ mua lại – tạo cơ hội bằng một nút</summary>
public class UpsellController : CrmControllerBase
{
    private readonly UpsellService _upsell;
    private readonly LoyaltyService _loyalty;
    public UpsellController(CrmDbContext db, UpsellService upsell, LoyaltyService loyalty) : base(db) { _upsell = upsell; _loyalty = loyalty; }

    public record Row(Customer Customer, UpsellSuggestion Suggestion);
    public record RepRow(Customer Customer, RepurchaseSuggestion Suggestion);

    private IQueryable<Customer> Buyers(int? ownerId)
    {
        var q = Db.Customers.VisibleTo(User, Db).Where(c => (c.Type == CustomerType.Customer || c.Type == CustomerType.Partner) && c.AnonymizedAt == null);
        if (ownerId.HasValue && User.SeesAll()) q = q.Where(c => c.OwnerId == ownerId);
        return q;
    }

    public async Task<IActionResult> Index(string tab = "cross", int? ownerId = null, int? productId = null, int minScore = 30, string? industry = null)
    {
        var customers = await Buyers(ownerId).Include(c => c.Owner).AsNoTracking().ToListAsync();
        if (!string.IsNullOrWhiteSpace(industry)) customers = customers.Where(c => c.Industry == industry).ToList();
        var byId = customers.ToDictionary(c => c.Id);
        var ids = byId.Keys.ToList();
        ViewBag.Settings = await _loyalty.SettingsAsync();
        if (tab == "repurchase")
        {
            var rep = (await _upsell.RepurchaseAsync(ids)).Select(r => new RepRow(byId[r.CustomerId], r)).ToList();
            ViewBag.Rep = rep;
            ViewBag.Total = rep.Sum(r => r.Suggestion.AvgOrderValue);
        }
        else
        {
            var rows = (await _upsell.SuggestAsync(ids, Math.Clamp(minScore, 10, 90), 3)).Where(s => productId == null || s.ProductId == productId)
                .Select(s => new Row(byId[s.CustomerId], s))
                .OrderByDescending(r => r.Suggestion.Score * (double)Math.Max(1, r.Suggestion.EstimatedValue)).Take(300).ToList();
            ViewBag.Rows = rows;
            ViewBag.Total = rows.Sum(r => r.Suggestion.EstimatedValue);
            ViewBag.Products = new SelectList(rows.Select(r => new { r.Suggestion.ProductId, r.Suggestion.ProductName }).DistinctBy(x => x.ProductId).OrderBy(x => x.ProductName), "ProductId", "ProductName", productId);
        }
        ViewBag.Tab = tab; ViewBag.OwnerId = ownerId; ViewBag.MinScore = minScore; ViewBag.Industry = industry; ViewBag.ProductId = productId;
        ViewBag.Industries = customers.Select(c => c.Industry).Where(i => !string.IsNullOrWhiteSpace(i)).Distinct().OrderBy(i => i).ToList();
        if (User.SeesAll())
            ViewBag.Owners = new SelectList(await Db.UsersInScope.Where(u => u.IsActive).OrderBy(u => u.FullName).Select(u => new { u.Id, u.FullName }).ToListAsync(), "Id", "FullName", ownerId);
        return View();
    }

    /// <summary>Tạo cơ hội từ gợi ý (productId trống = cơ hội mua lại)</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateOpportunity(int customerId, int? productId, string? returnUrl)
    {
        var c = await Buyers(null).FirstOrDefaultAsync(x => x.Id == customerId);
        if (c == null) return NotFound();
        if (!await CanAccessAsync(c, edit: false)) return NotAllowed();
        string name; decimal amount; string desc;
        if (productId.HasValue)
        {
            var s = (await _upsell.SuggestAsync(new[] { customerId }, 0, 100)).FirstOrDefault(x => x.ProductId == productId);
            var p = await Db.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == productId);
            if (p == null) return NotFound();
            name = I18n.T("Bán thêm {0} – {1}", p.Name, c.Name);
            amount = s?.EstimatedValue ?? p.UnitPrice;
            desc = I18n.T("Tạo từ gợi ý bán thêm (điểm phù hợp {0}).", s?.Score ?? 0) + (s != null && s.Reasons.Count > 0 ? "\n" + string.Join("\n", s.Reasons.Select(r => "• " + r)) : "");
        }
        else
        {
            var r = (await _upsell.RepurchaseAsync(new[] { customerId })).FirstOrDefault();
            name = I18n.T("Mua lại – {0}", c.Name);
            amount = r?.AvgOrderValue ?? 0;
            desc = r == null ? I18n.T("Tạo từ gợi ý mua lại.") : I18n.T("Tạo từ gợi ý mua lại: {0} lần mua, chu kỳ trung bình {1} ngày, đã {2} ngày chưa mua.", r.Purchases, r.AvgIntervalDays, r.DaysSinceLast);
        }
        var o = new Opportunity
        {
            Name = name.Length > 200 ? name[..200] : name, CustomerId = c.Id, Amount = amount, Stage = OpportunityStage.Prospecting, Probability = (int)OpportunityStage.Prospecting,
            ExpectedCloseDate = DateTime.Today.AddDays(45), OwnerId = c.OwnerId ?? CurrentUserId, Description = desc, CreatedAt = DateTime.Now,
            ContactId = await Db.Contacts.Where(x => x.CustomerId == c.Id && x.IsPrimary).Select(x => (int?)x.Id).FirstOrDefaultAsync()
        };
        Db.Opportunities.Add(o);
        await Db.SaveChangesAsync();
        Db.UpsellActions.Add(new UpsellAction { CustomerId = c.Id, ProductId = productId, Action = UpsellActionType.OpportunityCreated, OpportunityId = o.Id, ById = CurrentUserId, At = DateTime.Now });
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã tạo cơ hội \"{0}\".", o.Name);
        return RedirectToAction("Details", "Opportunities", new { id = o.Id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Dismiss(int customerId, int? productId, string? returnUrl)
    {
        var c = await Buyers(null).FirstOrDefaultAsync(x => x.Id == customerId);
        if (c == null) return NotFound();
        Db.UpsellActions.Add(new UpsellAction { CustomerId = c.Id, ProductId = productId, Action = UpsellActionType.Dismissed, ById = CurrentUserId, At = DateTime.Now });
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã ẩn gợi ý trong 180 ngày.");
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : Url.Action(nameof(Index))!);
    }
}

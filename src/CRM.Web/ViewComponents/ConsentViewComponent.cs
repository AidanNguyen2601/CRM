using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.ViewComponents;

public class ConsentModel
{
    public string Type { get; set; } = "";
    public int Id { get; set; }
    public Dictionary<ConsentPurpose, ConsentRecord> Current { get; set; } = new();
    public List<ConsentRecord> History { get; set; } = new();
    public DateTime? AnonymizedAt { get; set; }
}

/// <summary>Khối "Đồng ý xử lý dữ liệu": @await Component.InvokeAsync("Consent", new { type = "Contact", id = c.Id })</summary>
public class ConsentViewComponent : ViewComponent
{
    private readonly CrmDbContext _db;
    public ConsentViewComponent(CrmDbContext db) => _db = db;

    public async Task<IViewComponentResult> InvokeAsync(string type, int id)
    {
        var history = await _db.ConsentRecords.AsNoTracking().Where(r => r.SubjectType == type && r.SubjectId == id).OrderByDescending(r => r.RecordedAt).ThenByDescending(r => r.Id).Take(30).ToListAsync();
        var anonymized = await HttpContext.RequestServices.GetRequiredService<PrivacyService>().SubjectAsync(type, id);
        return View(new ConsentModel
        {
            Type = type, Id = id, History = history, AnonymizedAt = anonymized?.AnonymizedAt,
            Current = history.GroupBy(r => r.Purpose).ToDictionary(g => g.Key, g => g.First())
        });
    }
}

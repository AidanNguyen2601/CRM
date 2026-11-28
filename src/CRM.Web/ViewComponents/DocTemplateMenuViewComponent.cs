using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.ViewComponents;

public class DocTemplateMenuModel
{
    public string Type { get; set; } = "";
    public int Id { get; set; }
    public List<(int Id, string Name, bool IsDefault)> Templates { get; set; } = new();
    public bool PdfReady { get; set; }
    public bool CanEmail { get; set; }
}

/// <summary>Nút "In theo mẫu": @await Component.InvokeAsync("DocTemplateMenu", new { type = "Quote", id = q.Id })</summary>
public class DocTemplateMenuViewComponent : ViewComponent
{
    private readonly CrmDbContext _db;
    private readonly WordPdfConverter _pdf;
    public DocTemplateMenuViewComponent(CrmDbContext db, WordPdfConverter pdf) { _db = db; _pdf = pdf; }

    public async Task<IViewComponentResult> InvokeAsync(string type, int id)
    {
        var list = (await _db.DocumentTemplates.AsNoTracking().Where(t => t.DocType == type && t.IsActive)
            .OrderByDescending(t => t.IsDefault).ThenBy(t => t.Name).Select(t => new { t.Id, t.Name, t.IsDefault }).ToListAsync())
            .Select(t => (t.Id, t.Name, t.IsDefault)).ToList();
        var manager = UserClaimsPrincipal.IsInRole(AppRoles.Admin) || UserClaimsPrincipal.IsInRole(AppRoles.Manager);
        if (list.Count == 0 && !manager) return Content(string.Empty);
        return View(new DocTemplateMenuModel { Type = type, Id = id, Templates = list, PdfReady = _pdf.Available, CanEmail = EmailComposer.Types.Contains(type) });
    }
}

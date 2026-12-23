using System.Reflection;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using CRM.Web.Guide;
using CRM.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace CRM.Web.Controllers;

public class GuideIndexViewModel
{
    public string Query { get; set; } = "";
    public List<GuideModule> Modules { get; set; } = new();
    public GuideModule? Selected { get; set; }
    public HashSet<string> Allowed { get; set; } = new();
    public List<(GuideModule Module, GuideFunction Func)> Hits { get; set; } = new();
}

public record GuideSection(string Id, string Title, int Level);

public class GuideViewModel
{
    public string Html { get; init; } = "";
    public List<GuideSection> Sections { get; init; } = new();
}

/// <summary>Trang "Hướng dẫn sử dụng": hiển thị sổ tay (Guide/SO-TAY-HUONG-DAN.md nhúng trong ứng dụng) có mục lục và tìm kiếm</summary>
public class GuideController : Controller
{
    private readonly PermissionService _perms;
    public GuideController(PermissionService perms) { _perms = perms; }
    private static readonly Lazy<GuideViewModel> Cached = new(Build);

    public IActionResult Handbook() => View(Cached.Value);

    /// <summary>Hướng dẫn theo phân hệ: chọn phân hệ (m), tìm kiếm không phân biệt dấu (q)</summary>
    public IActionResult Index(string? m, string? q)
    {
        var vm = new GuideIndexViewModel { Query = q?.Trim() ?? "" };
        vm.Modules = GuideContent.Modules.ToList();
        vm.Selected = vm.Modules.FirstOrDefault(x => x.Key == m);
        vm.Allowed = GuideContent.Modules.SelectMany(x => x.Functions)
            .Where(f => (f.Perm == null || _perms.CanController(User, f.Perm)) && (!f.ManagerOnly || User.SeesAll()))
            .Select(f => f.Key).ToHashSet();
        if (vm.Query.Length > 0)
        {
            var key = Fold(vm.Query);
            vm.Hits = GuideContent.Modules.SelectMany(x => x.Functions.Select(f => (Module: x, Func: f)))
                .Where(t => Fold(string.Join(' ', t.Func.Title, t.Func.Purpose, t.Func.Why, string.Join(' ', t.Func.Steps), string.Join(' ', t.Func.Tips), t.Module.Title)).Contains(key))
                .ToList();
        }
        return View(vm);
    }

    private static string Fold(string s)
    {
        var n = s.ToLowerInvariant().Replace('đ', 'd').Normalize(System.Text.NormalizationForm.FormD);
        return new string(n.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
    }

    private static GuideViewModel Build()
    {
        string markdown;
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Guide.vi.md"))
        {
            if (s == null) return new GuideViewModel { Html = "<p>Chưa có nội dung hướng dẫn.</p>" };
            using var r = new StreamReader(s);
            markdown = r.ReadToEnd();
        }
        // Nội dung do hệ thống phát hành: vẫn tắt HTML thô để chỉ hiển thị Markdown
        var pipeline = new MarkdownPipelineBuilder().UseAdvancedExtensions().UseAutoIdentifiers().DisableHtml().Build();
        var doc = Markdown.Parse(markdown, pipeline);
        var sections = new List<GuideSection>();
        foreach (var h in doc.Descendants<HeadingBlock>().Where(h => h.Level is 2 or 3))
        {
            var title = string.Concat(h.Inline?.Descendants<LiteralInline>().Select(l => l.Content.ToString()) ?? Enumerable.Empty<string>());
            var id = h.GetAttributes().Id;
            if (!string.IsNullOrEmpty(id) && !string.IsNullOrWhiteSpace(title)) sections.Add(new GuideSection(id, title, h.Level));
        }
        foreach (var t in doc.Descendants<Table>()) t.GetAttributes().AddClass("table table-sm table-bordered guide-table");
        var html = Markdown.ToHtml(doc, pipeline);
        // Bảng cuộn ngang trên màn hình nhỏ
        html = Regex.Replace(html, "<table", "<div class=\"table-responsive\"><table").Replace("</table>", "</table></div>");
        return new GuideViewModel { Html = html, Sections = sections };
    }
}

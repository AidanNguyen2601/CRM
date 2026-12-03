using System.Reflection;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Microsoft.AspNetCore.Mvc;

namespace CRM.Web.Controllers;

public record GuideSection(string Id, string Title, int Level);

public class GuideViewModel
{
    public string Html { get; init; } = "";
    public List<GuideSection> Sections { get; init; } = new();
}

/// <summary>Trang "Hướng dẫn sử dụng": hiển thị sổ tay (Guide/SO-TAY-HUONG-DAN.md nhúng trong ứng dụng) có mục lục và tìm kiếm</summary>
public class GuideController : Controller
{
    private static readonly Lazy<GuideViewModel> Cached = new(Build);

    public IActionResult Index() => View(Cached.Value);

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

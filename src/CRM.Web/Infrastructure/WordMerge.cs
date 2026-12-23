using System.Diagnostics;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace CRM.Web.Infrastructure;

/// <summary>Dữ liệu trộn: trường đơn {{Bien}} và danh sách lặp theo dòng bảng ({{Dong.TenHang}}, {{Moc.TenDot}})</summary>
public class MergeData
{
    public Dictionary<string, string?> Fields { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, List<Dictionary<string, string?>>> Lists { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string Title { get; set; } = "";
    public string FileBase { get; set; } = "chung-tu";
}

/// <summary>
/// Trộn mẫu Word: thay {{Bien}} trong thân, đầu trang, chân trang (kể cả khi Word tách biến thành nhiều đoạn định dạng),
/// nhân dòng bảng có biến danh sách ({{Dong.*}} / {{Moc.*}}), giữ định dạng của ký tự đầu biến; xuống dòng trong giá trị thành ngắt dòng.
/// </summary>
public static class WordMerge
{
    private static readonly Regex Placeholder = new(@"\{\{\s*([\p{L}\w\.]+)\s*\}\}", RegexOptions.Compiled);
    private static readonly Regex ListRef = new(@"\{\{\s*([\p{L}\w]+)\.[\p{L}\w]+\s*\}\}", RegexOptions.Compiled);

    private static IEnumerable<OpenXmlPartRootElement> Roots(WordprocessingDocument doc)
    {
        var main = doc.MainDocumentPart ?? throw new InvalidDataException(I18n.T("Tệp không phải tài liệu Word hợp lệ."));
        if (main.Document != null) yield return main.Document;
        foreach (var h in main.HeaderParts) if (h.Header != null) yield return h.Header;
        foreach (var f in main.FooterParts) if (f.Footer != null) yield return f.Footer;
        if (main.FootnotesPart?.Footnotes != null) yield return main.FootnotesPart.Footnotes;
    }

    /// <summary>Kiểm tra tệp .docx hợp lệ và trả về danh sách tên biến có trong mẫu</summary>
    public static List<string> Placeholders(byte[] docx)
    {
        using var ms = new MemoryStream(docx);
        using var doc = WordprocessingDocument.Open(ms, false);
        var names = new List<string>();
        foreach (var root in Roots(doc))
            foreach (var p in root.Descendants<Paragraph>())
            {
                var text = string.Concat(p.Descendants<Text>().Select(t => t.Text));
                foreach (Match m in Placeholder.Matches(text)) names.Add(m.Groups[1].Value);
            }
        return names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static byte[] Merge(byte[] template, MergeData data)
    {
        using var ms = new MemoryStream();
        ms.Write(template, 0, template.Length);
        ms.Position = 0;
        using (var doc = WordprocessingDocument.Open(ms, true))
        {
            foreach (var root in Roots(doc).ToList())
            {
                // 1) Dòng bảng lặp theo danh sách
                foreach (var row in root.Descendants<TableRow>().ToList())
                {
                    var text = string.Concat(row.Descendants<Text>().Select(t => t.Text));
                    var m = ListRef.Match(text);
                    if (!m.Success || !data.Lists.TryGetValue(m.Groups[1].Value, out var items)) continue;
                    var listName = m.Groups[1].Value;
                    foreach (var item in items)
                    {
                        var clone = (TableRow)row.CloneNode(true);
                        foreach (var p in clone.Descendants<Paragraph>().ToList())
                            Replace(p, name =>
                            {
                                if (name.StartsWith(listName + ".", StringComparison.OrdinalIgnoreCase))
                                    return item.TryGetValue(name[(listName.Length + 1)..], out var v) ? v ?? "" : null;
                                return data.Fields.TryGetValue(name, out var g) ? g ?? "" : null;
                            });
                        row.InsertBeforeSelf(clone);
                    }
                    row.Remove();
                }
                // 2) Trường đơn
                foreach (var p in root.Descendants<Paragraph>().ToList())
                    Replace(p, name => data.Fields.TryGetValue(name, out var v) ? v ?? "" : null);
                root.Save();
            }
        }
        return ms.ToArray();
    }

    /// <summary>Thay biến trong một đoạn; biến không có dữ liệu (lookup trả null) giữ nguyên để người dùng phát hiện</summary>
    private static void Replace(Paragraph p, Func<string, string?> lookup)
    {
        var texts = p.Descendants<Text>().ToList();
        if (texts.Count == 0) return;
        var full = string.Concat(texts.Select(t => t.Text));
        if (!full.Contains("{{")) return;
        var matches = Placeholder.Matches(full);
        if (matches.Count == 0) return;
        var changed = false;
        for (var i = matches.Count - 1; i >= 0; i--)
        {
            var m = matches[i];
            var value = lookup(m.Groups[1].Value);
            if (value == null) continue;
            // Vị trí bắt đầu / kết thúc theo từng nút văn bản
            int pos = 0, sNode = -1, sOff = 0, eNode = -1, eOff = 0;
            var end = m.Index + m.Length;
            for (var k = 0; k < texts.Count; k++)
            {
                var len = texts[k].Text.Length;
                if (sNode < 0 && m.Index < pos + len) { sNode = k; sOff = m.Index - pos; }
                if (end <= pos + len) { eNode = k; eOff = end - pos; break; }
                pos += len;
            }
            if (sNode < 0 || eNode < 0) continue;
            if (sNode == eNode)
            {
                var t = texts[sNode];
                t.Text = t.Text[..sOff] + value + t.Text[eOff..];
            }
            else
            {
                texts[sNode].Text = texts[sNode].Text[..sOff] + value;
                for (var k = sNode + 1; k < eNode; k++) texts[k].Text = "";
                texts[eNode].Text = texts[eNode].Text[eOff..];
            }
            changed = true;
        }
        if (!changed) return;
        foreach (var t in texts)
        {
            t.Space = SpaceProcessingModeValues.Preserve;
            if (!t.Text.Contains('\n')) continue;
            // Xuống dòng trong giá trị → ngắt dòng trong Word
            var parts = t.Text.Replace("\r\n", "\n").Split('\n');
            t.Text = parts[0];
            OpenXmlElement after = t;
            for (var k = 1; k < parts.Length; k++)
            {
                var br = new Break();
                after.InsertAfterSelf(br);
                var nt = new Text(parts[k]) { Space = SpaceProcessingModeValues.Preserve };
                br.InsertAfterSelf(nt);
                after = nt;
            }
        }
    }
}

/// <summary>Chuyển .docx sang PDF bằng LibreOffice (soffice --headless). Tối đa 2 lượt chuyển đồng thời.</summary>
public class WordPdfConverter
{
    private static readonly SemaphoreSlim Gate = new(2);
    private readonly string? _soffice;
    private readonly ILogger<WordPdfConverter> _log;

    public WordPdfConverter(IConfiguration config, ILogger<WordPdfConverter> log)
    {
        _log = log;
        var candidates = new[]
        {
            config["Documents:Soffice"], "/usr/bin/soffice", "/usr/lib/libreoffice/program/soffice", "/opt/libreoffice/program/soffice",
            @"C:\Program Files\LibreOffice\program\soffice.exe", @"C:\Program Files (x86)\LibreOffice\program\soffice.exe"
        };
        _soffice = candidates.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p));
    }

    public bool Available => _soffice != null;

    public async Task<byte[]> ConvertAsync(byte[] docx, CancellationToken ct = default)
    {
        if (_soffice == null) throw new InvalidOperationException(I18n.T("Máy chủ chưa cài LibreOffice nên chưa xuất được PDF từ mẫu Word."));
        var dir = Path.Combine(Path.GetTempPath(), "crm-doc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        await Gate.WaitAsync(ct);
        try
        {
            var input = Path.Combine(dir, "document.docx");
            await File.WriteAllBytesAsync(input, docx, ct);
            var profile = new Uri(Path.Combine(dir, "profile")).AbsoluteUri;
            var psi = new ProcessStartInfo(_soffice)
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = dir
            };
            foreach (var a in new[] { "--headless", "--norestore", "--nolockcheck", "--nodefault", "-env:UserInstallation=" + profile, "--convert-to", "pdf", "--outdir", dir, input })
                psi.ArgumentList.Add(a);
            psi.Environment["HOME"] = dir;
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("soffice");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(90));
            var err = proc.StandardError.ReadToEndAsync(timeout.Token);
            try { await proc.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { try { proc.Kill(true); } catch { } throw new TimeoutException(I18n.T("Chuyển sang PDF quá thời gian cho phép.")); }
            var output = Path.Combine(dir, "document.pdf");
            if (!File.Exists(output))
            {
                _log.LogWarning("LibreOffice không tạo được PDF (mã {Code}): {Err}", proc.ExitCode, await err);
                throw new InvalidOperationException(I18n.T("Không chuyển được sang PDF. Kiểm tra lại mẫu Word."));
            }
            return await File.ReadAllBytesAsync(output, ct);
        }
        finally
        {
            Gate.Release();
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}

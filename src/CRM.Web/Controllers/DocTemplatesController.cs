using System.IO.Compression;
using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

/// <summary>
/// Mẫu chứng từ Word: quản lý mẫu .docx có trường trộn {{Bien}} và xuất chứng từ ra Word / PDF (một bản ghi hoặc hàng loạt),
/// lưu vào tài liệu của bản ghi hoặc đính kèm email.
/// </summary>
public class DocTemplatesController : CrmControllerBase
{
    private const int MaxSize = 10 * 1024 * 1024;
    private const string DocxMime = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
    private readonly DocumentDataService _data;
    private readonly WordPdfConverter _pdf;
    public DocTemplatesController(CrmDbContext db, DocumentDataService data, WordPdfConverter pdf) : base(db) { _data = data; _pdf = pdf; }

    [Authorize(Roles = AppRoles.ManagerGroup)]
    public async Task<IActionResult> Index(string? type)
    {
        ViewBag.Templates = await Db.DocumentTemplates.AsNoTracking().OrderBy(t => t.DocType).ThenByDescending(t => t.IsDefault).ThenBy(t => t.Name)
            .Select(t => new DocumentTemplate { Id = t.Id, Name = t.Name, DocType = t.DocType, Description = t.Description, FileName = t.FileName, Size = t.Size, IsDefault = t.IsDefault, IsActive = t.IsActive, CreatedAt = t.CreatedAt, UpdatedAt = t.UpdatedAt })
            .ToListAsync();
        ViewBag.Type = DocTypes.Get(type)?.Key;
        ViewBag.PdfReady = _pdf.Available;
        return View();
    }

    /// <summary>Tải file mẫu ví dụ có sẵn bố cục và biến của loại chứng từ</summary>
    [Authorize(Roles = AppRoles.ManagerGroup)]
    public IActionResult Sample(string type)
    {
        var def = DocTypes.Get(type);
        if (def == null) return NotFound();
        return File(SampleTemplates.Build(def), DocxMime, $"Mau_{def.Key}.docx");
    }

    [Authorize(Roles = AppRoles.ManagerGroup)]
    [HttpPost, ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxSize + 1024 * 1024)]
    public async Task<IActionResult> Save(int id, string name, string docType, string? description, bool isDefault, bool isActive, IFormFile? file, bool useSample = false)
    {
        var def = DocTypes.Get(docType);
        if (def == null || string.IsNullOrWhiteSpace(name)) { TempData["Error"] = I18n.T("Vui lòng nhập tên mẫu và chọn loại chứng từ."); return RedirectToAction(nameof(Index), new { type = docType }); }
        var t = id > 0 ? await Db.DocumentTemplates.FindAsync(id) : new DocumentTemplate { CreatedById = CurrentUserId, CreatedAt = DateTime.Now };
        if (t == null) return NotFound();
        byte[]? content = null; string? fileName = null;
        if (file is { Length: > 0 })
        {
            if (file.Length > MaxSize) { TempData["Error"] = I18n.T("Tệp mẫu tối đa 10 MB."); return RedirectToAction(nameof(Index), new { type = def.Key }); }
            if (!file.FileName.EndsWith(".docx", StringComparison.OrdinalIgnoreCase)) { TempData["Error"] = I18n.T("Chỉ nhận tệp Word .docx (Word 2007 trở lên). Tệp .doc cũ hãy mở bằng Word và lưu lại dạng .docx."); return RedirectToAction(nameof(Index), new { type = def.Key }); }
            using var ms = new MemoryStream();
            await file.CopyToAsync(ms);
            content = ms.ToArray(); fileName = Path.GetFileName(file.FileName);
        }
        else if (useSample) { content = SampleTemplates.Build(def); fileName = $"Mau_{def.Key}.docx"; }
        if (t.Id == 0 && content == null) { TempData["Error"] = I18n.T("Vui lòng chọn tệp mẫu .docx."); return RedirectToAction(nameof(Index), new { type = def.Key }); }
        List<string>? names = null;
        if (content != null)
        {
            try { names = WordMerge.Placeholders(content); }
            catch { TempData["Error"] = I18n.T("Tệp không phải tài liệu Word hợp lệ."); return RedirectToAction(nameof(Index), new { type = def.Key }); }
            t.Content = content; t.FileName = fileName!; t.Size = content.Length;
        }
        t.Name = name.Trim()[..Math.Min(150, name.Trim().Length)]; t.DocType = def.Key; t.Description = description; t.IsActive = isActive || t.Id == 0; t.IsDefault = isDefault; t.UpdatedAt = DateTime.Now;
        if (t.Id == 0) Db.DocumentTemplates.Add(t);
        if (t.IsDefault)
            foreach (var o in await Db.DocumentTemplates.Where(x => x.DocType == def.Key && x.Id != t.Id && x.IsDefault).ToListAsync()) o.IsDefault = false;
        await Db.SaveChangesAsync();
        var msg = I18n.T("Đã lưu mẫu \"{0}\".", t.Name);
        if (names != null)
        {
            var unknown = names.Where(n => !DocTypes.Known(def).Contains(n)).ToList();
            msg += " " + I18n.T("Tìm thấy {0} biến trộn.", names.Count);
            if (unknown.Count > 0) TempData["Error"] = I18n.T("Mẫu có biến không thuộc loại chứng từ này (sẽ giữ nguyên khi xuất): {0}", string.Join(", ", unknown.Select(u => "{{" + u + "}}")));
        }
        TempData["Success"] = msg;
        return RedirectToAction(nameof(Index), new { type = def.Key });
    }

    [Authorize(Roles = AppRoles.ManagerGroup)]
    public async Task<IActionResult> Download(int id)
    {
        var t = await Db.DocumentTemplates.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return t == null ? NotFound() : File(t.Content, DocxMime, t.FileName);
    }

    [Authorize(Roles = AppRoles.ManagerGroup)]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var t = await Db.DocumentTemplates.FindAsync(id);
        if (t == null) return NotFound();
        Db.DocumentTemplates.Remove(t);
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã xóa mẫu \"{0}\".", t.Name);
        return RedirectToAction(nameof(Index), new { type = t.DocType });
    }

    // ================== Xuất chứng từ ==================

    private async Task<(byte[] Bytes, string Name, string Mime)> RenderAsync(DocumentTemplate t, MergeData data, string format)
    {
        var docx = WordMerge.Merge(t.Content, data);
        var baseName = data.FileBase + "_" + PdfService.SafeFileName(t.Name);
        if (format == "pdf") return (await _pdf.ConvertAsync(docx, HttpContext.RequestAborted), baseName + ".pdf", "application/pdf");
        return (docx, baseName + ".docx", DocxMime);
    }

    /// <summary>Xuất một bản ghi theo mẫu: format = docx | pdf; mode = download | save (lưu vào tài liệu) | email (lưu rồi mở soạn email)</summary>
    public async Task<IActionResult> Generate(int templateId, int id, string format = "docx", string mode = "download")
    {
        var t = await Db.DocumentTemplates.AsNoTracking().FirstOrDefaultAsync(x => x.Id == templateId && x.IsActive);
        var def = DocTypes.Get(t?.DocType);
        if (t == null || def == null) return NotFound();
        var data = await _data.BuildAsync(def.Key, id, User);
        if (data == null) return NotAllowed();
        format = format == "pdf" ? "pdf" : "docx";
        (byte[] Bytes, string Name, string Mime) file;
        try { file = await RenderAsync(t, data, format); }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or InvalidDataException)
        {
            TempData["Error"] = ex.Message;
            return Redirect(Request.Headers.Referer.ToString() is { Length: > 0 } r && Url.IsLocalUrl(new Uri(r).PathAndQuery) ? new Uri(r).PathAndQuery : "/");
        }
        DataAccessLog.Write(Db, "Export", I18n.T("Xuất chứng từ theo mẫu \"{0}\": {1}", t.Name, data.Title), null, format.ToUpperInvariant());
        if (mode is "save" or "email")
        {
            var att = await HttpContext.RequestServices.GetRequiredService<AttachmentService>().SaveBytesAsync(def.Target, id, file.Name, file.Bytes, I18n.T("Tạo từ mẫu \"{0}\"", t.Name), CurrentUserId);
            await Db.SaveChangesAsync();
            if (mode == "email" && EmailComposer.Types.Contains(def.Key))
                return RedirectToAction("Compose", "Emails", new { type = def.Key, id, attach = att.Id });
            TempData["Success"] = I18n.T("Đã lưu \"{0}\" vào tài liệu của bản ghi.", file.Name);
            return Redirect(DetailsUrl(def.Key, id));
        }
        await Db.SaveChangesAsync();
        return File(file.Bytes, file.Mime, file.Name);
    }

    private static string DetailsUrl(string type, int id) => type switch
    {
        "Quote" => $"/Quotes/Details/{id}", "Contract" => $"/Contracts/Details/{id}", "Invoice" => $"/Invoices/Details/{id}", "Payment" => $"/Payments/Details/{id}",
        "Customer" => $"/Customers/Details/{id}", "Opportunity" => $"/Opportunities/Details/{id}", _ => $"/Tickets/Details/{id}"
    };

    /// <summary>Chọn nhiều bản ghi để trộn hàng loạt</summary>
    public async Task<IActionResult> Batch(int id, string? q)
    {
        var t = await Db.DocumentTemplates.AsNoTracking().Where(x => x.Id == id && x.IsActive).Select(x => new DocumentTemplate { Id = x.Id, Name = x.Name, DocType = x.DocType }).FirstOrDefaultAsync();
        if (t == null) return NotFound();
        var term = q?.Trim();
        bool Has(string? s) => string.IsNullOrEmpty(term) || (s != null && s.Contains(term, StringComparison.OrdinalIgnoreCase));
        List<(int Id, string Title, string? Sub, DateTime Date)> rows = t.DocType switch
        {
            "Quote" => (await Db.Quotes.VisibleTo(User, Db).OrderByDescending(x => x.Id).Take(500).Select(x => new { x.Id, x.Number, C = x.Customer!.Name, x.QuoteDate }).ToListAsync()).Select(x => (x.Id, x.Number, (string?)x.C, x.QuoteDate)).ToList(),
            "Contract" => (await Db.Contracts.VisibleTo(User, Db).OrderByDescending(x => x.Id).Take(500).Select(x => new { x.Id, x.Number, x.Title, C = x.Customer!.Name, x.CreatedAt }).ToListAsync()).Select(x => (x.Id, x.Number + " – " + x.Title, (string?)x.C, x.CreatedAt)).ToList(),
            "Invoice" => (await Db.Invoices.VisibleTo(User, Db).OrderByDescending(x => x.Id).Take(500).Select(x => new { x.Id, x.Symbol, x.Number, C = x.Customer!.Name, x.InvoiceDate }).ToListAsync()).Select(x => (x.Id, x.Symbol + " – " + x.Number, (string?)x.C, x.InvoiceDate)).ToList(),
            "Payment" => (await Db.Payments.VisibleTo(User, Db).OrderByDescending(x => x.Id).Take(500).Select(x => new { x.Id, x.Number, C = x.Customer!.Name, x.PaymentDate }).ToListAsync()).Select(x => (x.Id, x.Number, (string?)x.C, x.PaymentDate)).ToList(),
            "Customer" => (await Db.Customers.VisibleTo(User, Db).Where(x => x.AnonymizedAt == null).OrderBy(x => x.Name).Take(500).Select(x => new { x.Id, x.Name, x.Code, x.CreatedAt }).ToListAsync()).Select(x => (x.Id, x.Name, (string?)x.Code, x.CreatedAt)).ToList(),
            "Opportunity" => (await Db.Opportunities.VisibleTo(User, Db).OrderByDescending(x => x.Id).Take(500).Select(x => new { x.Id, x.Name, C = x.Customer!.Name, x.CreatedAt }).ToListAsync()).Select(x => (x.Id, x.Name, (string?)x.C, x.CreatedAt)).ToList(),
            _ => (await Db.Tickets.VisibleTo(User, Db).OrderByDescending(x => x.Id).Take(500).Select(x => new { x.Id, x.Number, x.Subject, C = x.Customer!.Name, x.CreatedAt }).ToListAsync()).Select(x => (x.Id, x.Number + " – " + x.Subject, (string?)x.C, x.CreatedAt)).ToList()
        };
        ViewBag.Rows = rows.Where(r => Has(r.Title) || Has(r.Sub)).Take(300).ToList();
        ViewBag.Q = q;
        ViewBag.PdfReady = _pdf.Available;
        return View(t);
    }

    /// <summary>Trộn hàng loạt → tệp ZIP (mỗi bản ghi một tệp Word / PDF). Tối đa 100 bản ghi mỗi lần.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> BatchRun(int id, int[] ids, string format = "docx")
    {
        var t = await Db.DocumentTemplates.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.IsActive);
        var def = DocTypes.Get(t?.DocType);
        if (t == null || def == null) return NotFound();
        if (ids.Length == 0) { TempData["Error"] = I18n.T("Chọn ít nhất một bản ghi."); return RedirectToAction(nameof(Batch), new { id }); }
        if (ids.Length > 100) { TempData["Error"] = I18n.T("Mỗi lần trộn tối đa 100 bản ghi."); return RedirectToAction(nameof(Batch), new { id }); }
        format = format == "pdf" ? "pdf" : "docx";
        using var zipStream = new MemoryStream();
        var n = 0; var errors = new List<string>();
        using (var zip = new ZipArchive(zipStream, ZipArchiveMode.Create, true))
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rid in ids.Distinct())
            {
                var data = await _data.BuildAsync(def.Key, rid, User);
                if (data == null) continue;
                try
                {
                    var f = await RenderAsync(t, data, format);
                    var name = f.Name;
                    for (var k = 2; !used.Add(name); k++) name = Path.GetFileNameWithoutExtension(f.Name) + $"_{k}" + Path.GetExtension(f.Name);
                    var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
                    await using var es = entry.Open();
                    await es.WriteAsync(f.Bytes);
                    n++;
                }
                catch (Exception ex) when (ex is InvalidOperationException or TimeoutException) { errors.Add(data.Title + ": " + ex.Message); if (errors.Count > 3) break; }
            }
        }
        if (n == 0) { TempData["Error"] = errors.Count > 0 ? string.Join(" ", errors) : I18n.T("Không có bản ghi nào trong vùng dữ liệu của bạn."); return RedirectToAction(nameof(Batch), new { id }); }
        DataAccessLog.Write(Db, "Export", I18n.T("Trộn hàng loạt theo mẫu \"{0}\"", t.Name), n, format.ToUpperInvariant());
        await Db.SaveChangesAsync();
        return File(zipStream.ToArray(), "application/zip", $"{PdfService.SafeFileName(t.Name)}_{DateTime.Now:yyyyMMdd-HHmm}.zip");
    }
}

using System.Text;
using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

/// <summary>
/// Bảo vệ dữ liệu cá nhân (Nghị định 13/2023/NĐ-CP, Luật Bảo vệ dữ liệu cá nhân): nhật ký đồng ý theo mục đích, yêu cầu của chủ thể dữ liệu
/// (xem / xuất / sửa / xóa / rút đồng ý) có hạn xử lý, ẩn danh hoá, che thông tin liên hệ, nhật ký truy xuất dữ liệu, chính sách lưu trữ.
/// </summary>
public class PrivacyController : CrmControllerBase
{
    private readonly PrivacyService _privacy;
    private readonly ConsentService _consent;
    public PrivacyController(CrmDbContext db, PrivacyService privacy, ConsentService consent) : base(db) { _privacy = privacy; _consent = consent; }

    /// <summary>Chủ thể có thuộc vùng dữ liệu người dùng được xem không</summary>
    private async Task<bool> VisibleAsync(string type, int id) => type switch
    {
        nameof(Contact) => await Db.Contacts.VisibleTo(User, Db).AnyAsync(x => x.Id == id),
        nameof(Lead) => await Db.Leads.VisibleTo(User, Db).AnyAsync(x => x.Id == id),
        nameof(Customer) => await Db.Customers.VisibleTo(User, Db).AnyAsync(x => x.Id == id),
        _ => false
    };

    [Authorize(Roles = AppRoles.ManagerGroup)]
    public async Task<IActionResult> Index(string? status = "open")
    {
        var q = Db.DataSubjectRequests.AsNoTracking().Include(r => r.AssignedTo).AsQueryable();
        if (status == "open") q = q.Where(r => r.Status == DsrStatus.New || r.Status == DsrStatus.InProgress);
        ViewBag.Status = status;
        ViewBag.Requests = await q.OrderBy(r => r.Status == DsrStatus.Completed || r.Status == DsrStatus.Rejected).ThenBy(r => r.DueAt).Take(200).ToListAsync();
        ViewBag.OpenCount = await Db.DataSubjectRequests.CountAsync(r => r.Status == DsrStatus.New || r.Status == DsrStatus.InProgress);
        ViewBag.OverdueCount = await Db.DataSubjectRequests.CountAsync(r => (r.Status == DsrStatus.New || r.Status == DsrStatus.InProgress) && r.DueAt < DateTime.Now);
        // Trạng thái đồng ý hiện tại theo mục đích (bản ghi mới nhất của từng chủ thể)
        var latest = await Db.ConsentRecords.AsNoTracking()
            .GroupBy(r => new { r.SubjectType, r.SubjectId, r.Purpose }).Select(g => g.OrderByDescending(r => r.RecordedAt).ThenByDescending(r => r.Id).First())
            .ToListAsync();
        ViewBag.Consents = latest.GroupBy(r => r.Purpose).ToDictionary(g => g.Key, g => (Granted: g.Count(r => r.Granted), Withdrawn: g.Count(r => !r.Granted)));
        ViewBag.Access = await Db.AuditLogs.AsNoTracking().Where(a => a.EntityType == DataAccessLog.Type || a.Action == "Anonymize").OrderByDescending(a => a.Id).Take(30).ToListAsync();
        ViewBag.Anonymized = await Db.Contacts.IgnoreQueryFilters().CountAsync(c => c.AnonymizedAt != null) + await Db.Leads.IgnoreQueryFilters().CountAsync(c => c.AnonymizedAt != null)
            + await Db.Customers.IgnoreQueryFilters().CountAsync(c => c.AnonymizedAt != null);
        ViewBag.Settings = await _privacy.SettingsAsync();
        return View();
    }

    // ---------------- Cấu hình ----------------

    [Authorize(Roles = AppRoles.Admin)]
    public async Task<IActionResult> Settings() => View(await _privacy.SettingsAsync());

    [Authorize(Roles = AppRoles.Admin)]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSettings(PrivacySettings model, string[]? unmasked)
    {
        model.UnmaskedRoles = (unmasked ?? Array.Empty<string>()).Where(r => AppRoles.All.Contains(r)).Distinct().ToList();
        model.LeadRetentionMonths = Math.Clamp(model.LeadRetentionMonths, 6, 120);
        model.DsrDueDays = Math.Clamp(model.DsrDueDays, 1, 60);
        await _privacy.SaveSettingsAsync(model);
        AuditTrail.Write(Db, "Privacy", 0, "Update", I18n.T("Cấu hình bảo vệ dữ liệu cá nhân"), new[]
        {
            new AuditChange(I18n.T("Che SĐT / email"), null, model.MaskEnabled ? I18n.T("Bật") : I18n.T("Tắt")),
            new AuditChange(I18n.T("Bắt buộc đồng ý nhận email tiếp thị"), null, model.RequireMarketingConsent ? I18n.T("Bật") : I18n.T("Tắt")),
            new AuditChange(I18n.T("Chính sách lưu trữ lead"), null, model.RetentionEnabled ? I18n.T("{0} tháng", model.LeadRetentionMonths) : I18n.T("Tắt"))
        });
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã lưu cấu hình bảo vệ dữ liệu cá nhân.");
        return RedirectToAction(nameof(Settings));
    }

    // ---------------- Yêu cầu của chủ thể dữ liệu ----------------

    [Authorize(Roles = AppRoles.ManagerGroup)]
    public async Task<IActionResult> NewRequest(string? subjectType, int? subjectId)
    {
        var s = await _privacy.SettingsAsync();
        var r = new DataSubjectRequest { ReceivedAt = DateTime.Now, DueAt = DateTime.Now.AddDays(s.DsrDueDays), AssignedToId = CurrentUserId, Channel = "Email" };
        if (subjectType != null && subjectId.HasValue && await VisibleAsync(subjectType, subjectId.Value) && await _privacy.SubjectAsync(subjectType, subjectId.Value) is { } subj)
        {
            r.SubjectType = subjectType; r.SubjectId = subjectId; r.RequesterName = subj.Name; r.RequesterEmail = subj.Email; r.RequesterPhone = subj.Phone;
        }
        await LoadUsersAsync(r.AssignedToId);
        return View("RequestForm", r);
    }

    [Authorize(Roles = AppRoles.ManagerGroup)]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveRequest(DataSubjectRequest model)
    {
        ModelState.Remove(nameof(model.Number));
        if (model.SubjectType != null && (!PrivacyService.SubjectTypes.Contains(model.SubjectType) || model.SubjectId == null || !await VisibleAsync(model.SubjectType, model.SubjectId.Value)))
        { model.SubjectType = null; model.SubjectId = null; }
        if (model.DueAt < model.ReceivedAt) ModelState.AddModelError(nameof(model.DueAt), I18n.T("Hạn xử lý phải sau ngày tiếp nhận."));
        if (!ModelState.IsValid) { await LoadUsersAsync(model.AssignedToId); return View("RequestForm", model); }
        DataSubjectRequest r;
        if (model.Id == 0)
        {
            r = new DataSubjectRequest { Number = await _privacy.NextNumberAsync(), CreatedById = CurrentUserId, CreatedAt = DateTime.Now, Status = DsrStatus.New };
            Db.DataSubjectRequests.Add(r);
        }
        else r = await Db.DataSubjectRequests.FindAsync(model.Id) ?? throw new InvalidOperationException();
        r.Type = model.Type; r.SubjectType = model.SubjectType; r.SubjectId = model.SubjectId; r.RequesterName = model.RequesterName.Trim();
        r.RequesterEmail = model.RequesterEmail; r.RequesterPhone = model.RequesterPhone; r.Channel = model.Channel; r.Details = model.Details;
        r.ReceivedAt = model.ReceivedAt; r.DueAt = model.DueAt; r.AssignedToId = model.AssignedToId;
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã lưu yêu cầu {0}.", r.Number);
        return RedirectToAction("Request", new { id = r.Id });
    }

    [Authorize(Roles = AppRoles.ManagerGroup)]
    public async Task<IActionResult> EditRequest(int id)
    {
        var r = await Db.DataSubjectRequests.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (r == null) return NotFound();
        await LoadUsersAsync(r.AssignedToId);
        return View("RequestForm", r);
    }

    [Authorize(Roles = AppRoles.ManagerGroup)]
    [ActionName("Request")]
    public async Task<IActionResult> RequestDetails(int id)
    {
        var r = await Db.DataSubjectRequests.AsNoTracking().Include(x => x.AssignedTo).FirstOrDefaultAsync(x => x.Id == id);
        if (r == null) return NotFound();
        if (r.SubjectType != null && r.SubjectId.HasValue)
        {
            ViewBag.Subject = await _privacy.SubjectAsync(r.SubjectType, r.SubjectId.Value);
            ViewBag.Consents = await _consent.StatusAsync(r.SubjectType, r.SubjectId.Value);
        }
        // Gợi ý chủ thể khớp email / điện thoại người yêu cầu
        if (r.SubjectId == null && (!string.IsNullOrWhiteSpace(r.RequesterEmail) || !string.IsNullOrWhiteSpace(r.RequesterPhone)))
        {
            var email = r.RequesterEmail?.Trim(); var phone = r.RequesterPhone?.Trim();
            var matches = new List<(string Type, int Id, string Name, string? Extra)>();
            matches.AddRange((await Db.Contacts.VisibleTo(User, Db).Where(c => (email != null && c.Email == email) || (phone != null && c.Phone == phone)).Select(c => new { c.Id, c.FullName, Cust = c.Customer!.Name }).Take(10).ToListAsync())
                .Select(c => (nameof(Contact), c.Id, c.FullName, (string?)c.Cust)));
            matches.AddRange((await Db.Leads.VisibleTo(User, Db).Where(c => (email != null && c.Email == email) || (phone != null && c.Phone == phone)).Select(c => new { c.Id, c.FullName, c.Company }).Take(10).ToListAsync())
                .Select(c => (nameof(Lead), c.Id, c.FullName, c.Company)));
            matches.AddRange((await Db.Customers.VisibleTo(User, Db).Where(c => (email != null && c.Email == email) || (phone != null && c.Phone == phone)).Select(c => new { c.Id, c.Name, c.Code }).Take(10).ToListAsync())
                .Select(c => (nameof(Customer), c.Id, c.Name, (string?)c.Code)));
            ViewBag.Matches = matches;
        }
        return View("Request", r);
    }

    [Authorize(Roles = AppRoles.ManagerGroup)]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> LinkSubject(int id, string subjectType, int subjectId)
    {
        var r = await Db.DataSubjectRequests.FindAsync(id);
        if (r == null) return NotFound();
        if (!PrivacyService.SubjectTypes.Contains(subjectType) || !await VisibleAsync(subjectType, subjectId)) return NotAllowed();
        r.SubjectType = subjectType; r.SubjectId = subjectId;
        if (r.Status == DsrStatus.New) r.Status = DsrStatus.InProgress;
        await Db.SaveChangesAsync();
        return RedirectToAction("Request", new { id });
    }

    /// <summary>Tải bản sao dữ liệu cá nhân của chủ thể (JSON)</summary>
    [Authorize(Roles = AppRoles.ManagerGroup)]
    public async Task<IActionResult> ExportSubject(int id)
    {
        var r = await Db.DataSubjectRequests.FindAsync(id);
        if (r?.SubjectType == null || r.SubjectId == null) return NotFound();
        if (!await VisibleAsync(r.SubjectType, r.SubjectId.Value)) return NotAllowed();
        var json = await _privacy.ExportAsync(r.SubjectType, r.SubjectId.Value);
        DataAccessLog.Write(Db, "DsrExport", I18n.T("Xuất dữ liệu chủ thể theo yêu cầu {0}", r.Number), null, $"{r.SubjectType} #{r.SubjectId}");
        if (r.Status == DsrStatus.New) r.Status = DsrStatus.InProgress;
        await Db.SaveChangesAsync();
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(json)).ToArray(), "application/json; charset=utf-8", $"{r.Number}-du-lieu-ca-nhan.json");
    }

    /// <summary>Ẩn danh hoá chủ thể (xóa dữ liệu cá nhân, giữ chứng từ kế toán)</summary>
    [Authorize(Roles = AppRoles.ManagerGroup)]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Anonymize(int id)
    {
        var r = await Db.DataSubjectRequests.FindAsync(id);
        if (r?.SubjectType == null || r.SubjectId == null) return NotFound();
        if (!await VisibleAsync(r.SubjectType, r.SubjectId.Value)) return NotAllowed();
        var ok = await _privacy.AnonymizeAsync(r.SubjectType, r.SubjectId.Value, I18n.T("Yêu cầu {0} của chủ thể dữ liệu", r.Number));
        r = await Db.DataSubjectRequests.FindAsync(id);
        r!.Status = DsrStatus.Completed; r.CompletedAt = DateTime.Now;
        r.Resolution = ((r.Resolution ?? "") + "\n" + I18n.T("[{0}] Đã ẩn danh hoá dữ liệu cá nhân trong CRM.", DateTime.Now.ToString("dd/MM/yyyy HH:mm"))).Trim();
        await Db.SaveChangesAsync();
        TempData[ok ? "Success" : "Error"] = ok ? I18n.T("Đã ẩn danh hoá dữ liệu cá nhân và hoàn thành yêu cầu {0}.", r.Number) : I18n.T("Chủ thể đã được ẩn danh hoá trước đó.");
        return RedirectToAction("Request", new { id });
    }

    /// <summary>Rút đồng ý toàn bộ mục đích tiếp thị theo yêu cầu (rút đồng ý / phản đối / hạn chế xử lý)</summary>
    [Authorize(Roles = AppRoles.ManagerGroup)]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> WithdrawAll(int id)
    {
        var r = await Db.DataSubjectRequests.FindAsync(id);
        if (r?.SubjectType == null || r.SubjectId == null) return NotFound();
        if (!await VisibleAsync(r.SubjectType, r.SubjectId.Value)) return NotAllowed();
        var subj = await _privacy.SubjectAsync(r.SubjectType, r.SubjectId.Value);
        foreach (var p in new[] { ConsentPurpose.EmailMarketing, ConsentPurpose.SmsMarketing, ConsentPurpose.PhoneMarketing, ConsentPurpose.ThirdParty })
            _consent.Record(r.SubjectType, r.SubjectId.Value, subj?.Email, p, false, ConsentSource.Request, I18n.T("Yêu cầu {0}", r.Number), CurrentUserId);
        var stamp = DateTime.Now;
        await Db.JourneyEnrollments.Where(x => x.SubjectType == r.SubjectType && x.SubjectId == r.SubjectId && x.Status == EnrollmentStatus.Active)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, EnrollmentStatus.Exited).SetProperty(x => x.FinishedAt, stamp).SetProperty(x => x.ExitReason, I18n.T("Rút đồng ý")));
        if (r.Status == DsrStatus.New) r.Status = DsrStatus.InProgress;
        r.Resolution = ((r.Resolution ?? "") + "\n" + I18n.T("[{0}] Đã ghi nhận rút đồng ý email / SMS / gọi điện tiếp thị và chia sẻ bên thứ ba.", DateTime.Now.ToString("dd/MM/yyyy HH:mm"))).Trim();
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã ghi nhận rút đồng ý tiếp thị cho chủ thể.");
        return RedirectToAction("Request", new { id });
    }

    [Authorize(Roles = AppRoles.ManagerGroup)]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CloseRequest(int id, DsrStatus status, string? resolution)
    {
        var r = await Db.DataSubjectRequests.FindAsync(id);
        if (r == null) return NotFound();
        if (status is not (DsrStatus.Completed or DsrStatus.Rejected or DsrStatus.InProgress)) return BadRequest();
        if (status == DsrStatus.Rejected && string.IsNullOrWhiteSpace(resolution)) { TempData["Error"] = I18n.T("Vui lòng nêu lý do từ chối."); return RedirectToAction("Request", new { id }); }
        r.Status = status;
        if (!string.IsNullOrWhiteSpace(resolution)) r.Resolution = ((r.Resolution ?? "") + "\n" + $"[{DateTime.Now:dd/MM/yyyy HH:mm}] " + resolution.Trim()).Trim();
        r.CompletedAt = status == DsrStatus.InProgress ? null : DateTime.Now;
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã cập nhật yêu cầu {0}: {1}.", r.Number, status.GetDisplayName());
        return RedirectToAction("Request", new { id });
    }

    // ---------------- Đồng ý (dùng trên trang khách hàng / liên hệ / lead) ----------------

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Consent(string type, int id, ConsentPurpose purpose, bool granted, string? evidence, string? returnUrl)
    {
        if (!PrivacyService.SubjectTypes.Contains(type) || !await VisibleAsync(type, id)) return NotAllowed();
        if (string.IsNullOrWhiteSpace(evidence)) { TempData["Error"] = I18n.T("Vui lòng ghi căn cứ (cách thức / thời điểm chủ thể đồng ý hoặc từ chối)."); return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : "/"); }
        var subj = await _privacy.SubjectAsync(type, id);
        _consent.Record(type, id, subj?.Email, purpose, granted, ConsentSource.Manual, evidence, CurrentUserId, HttpContext.Connection.RemoteIpAddress?.ToString());
        var stamp = DateTime.Now;
        if (!granted && purpose == ConsentPurpose.EmailMarketing)
            await Db.JourneyEnrollments.Where(x => x.SubjectType == type && x.SubjectId == id && x.Status == EnrollmentStatus.Active)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, EnrollmentStatus.Exited).SetProperty(x => x.FinishedAt, stamp).SetProperty(x => x.ExitReason, I18n.T("Rút đồng ý")));
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã ghi nhận: {0} – {1}.", purpose.GetDisplayName(), granted ? I18n.T("đồng ý") : I18n.T("rút đồng ý / từ chối"));
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : "/");
    }

    /// <summary>Hiện số điện thoại / email đang bị che (ghi nhật ký truy xuất)</summary>
    [HttpGet]
    public async Task<IActionResult> Reveal(string type, int id)
    {
        if (!PrivacyService.SubjectTypes.Contains(type) || !await VisibleAsync(type, id)) return StatusCode(403);
        var s = await _privacy.SubjectAsync(type, id);
        if (s == null) return NotFound();
        DataAccessLog.Write(Db, "Reveal", I18n.T("Xem thông tin liên hệ: {0}", s.Value.Name), null, $"{type} #{id}");
        await Db.SaveChangesAsync();
        var idNumber = type == nameof(Customer) ? await Db.Customers.Where(c => c.Id == id).Select(c => c.IdNumber).FirstOrDefaultAsync() : null;
        return Json(new { phone = s.Value.Phone, email = s.Value.Email, idNumber });
    }

    private async Task LoadUsersAsync(int? selected) =>
        ViewBag.Users = new SelectList(await Db.Users.AsNoTracking().Where(u => u.IsActive && (u.Role == AppRoles.Admin || u.Role == AppRoles.Manager)).OrderBy(u => u.FullName)
            .Select(u => new { u.Id, u.FullName }).ToListAsync(), "Id", "FullName", selected);
}

using System.Net;
using System.Security.Claims;
using System.Text.Json;
using CRM.Web.Data;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Html;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Infrastructure;

/// <summary>Cấu hình bảo vệ dữ liệu cá nhân (AppSettings "privacy.settings")</summary>
public class PrivacySettings
{
    public const string Key = "privacy.settings";
    /// <summary>Che số điện thoại / email với vai trò không có trong UnmaskedRoles (bấm "Hiện" để xem – có ghi nhật ký)</summary>
    public bool MaskEnabled { get; set; }
    public List<string> UnmaskedRoles { get; set; } = new() { AppRoles.Admin, AppRoles.Manager };
    /// <summary>Chỉ gửi email tiếp thị (chiến dịch, hành trình) cho người đã đồng ý rõ ràng; false = gửi cho mọi người trừ người đã từ chối</summary>
    public bool RequireMarketingConsent { get; set; }
    /// <summary>Tự ẩn danh hoá lead không chuyển đổi, không có hoạt động sau N tháng</summary>
    public bool RetentionEnabled { get; set; }
    public int LeadRetentionMonths { get; set; } = 24;
    /// <summary>Hạn xử lý yêu cầu của chủ thể dữ liệu (ngày)</summary>
    public int DsrDueDays { get; set; } = 3;
    /// <summary>Thông báo xử lý dữ liệu cá nhân (dán vào form website / cổng khách hàng)</summary>
    public string? PrivacyNotice { get; set; }
}

/// <summary>Nhật ký đồng ý theo mục đích</summary>
public class ConsentService
{
    private readonly CrmDbContext _db;
    public ConsentService(CrmDbContext db) => _db = db;

    /// <summary>Thêm bản ghi đồng ý / rút đồng ý (lưu cùng SaveChanges của người gọi)</summary>
    public ConsentRecord Record(string type, int id, string? email, ConsentPurpose purpose, bool granted, ConsentSource source, string? evidence, int? userId, string? ip = null) =>
        Add(_db, type, id, email, purpose, granted, source, evidence, userId, ip);

    public static ConsentRecord Add(CrmDbContext db, string type, int id, string? email, ConsentPurpose purpose, bool granted, ConsentSource source, string? evidence, int? userId, string? ip = null)
    {
        var r = new ConsentRecord
        {
            SubjectType = type, SubjectId = id, Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant(), Purpose = purpose, Granted = granted,
            Source = source, Evidence = evidence is { Length: > 500 } ? evidence[..500] : evidence, Ip = ip, RecordedById = userId, RecordedAt = DateTime.Now
        };
        db.ConsentRecords.Add(r);
        return r;
    }

    /// <summary>Trạng thái hiện tại theo từng mục đích (bản ghi mới nhất)</summary>
    public async Task<Dictionary<ConsentPurpose, ConsentRecord>> StatusAsync(string type, int id) =>
        (await _db.ConsentRecords.AsNoTracking().Where(r => r.SubjectType == type && r.SubjectId == id).OrderBy(r => r.RecordedAt).ThenBy(r => r.Id).ToListAsync())
            .GroupBy(r => r.Purpose).ToDictionary(g => g.Key, g => g.Last());

    public record Target(string Type, int Id, string? Email);

    /// <summary>Lọc người không được gửi email tiếp thị: đã rút đồng ý (theo bản ghi hoặc theo địa chỉ email), hoặc chưa đồng ý khi bắt buộc đồng ý rõ ràng</summary>
    public async Task<HashSet<string>> BlockedForEmailMarketingAsync(IEnumerable<Target> targets, bool requireConsent)
    {
        var list = targets.ToList();
        var blocked = new HashSet<string>();
        if (list.Count == 0) return blocked;
        var emails = list.Where(t => !string.IsNullOrWhiteSpace(t.Email)).Select(t => t.Email!.Trim().ToLowerInvariant()).Distinct().ToList();
        var records = await _db.ConsentRecords.AsNoTracking().Where(r => r.Purpose == ConsentPurpose.EmailMarketing && (r.Email != null && emails.Contains(r.Email)
                || list.Select(t => t.Type + ":" + t.Id).Contains(r.SubjectType + ":" + r.SubjectId)))
            .Select(r => new { r.SubjectType, r.SubjectId, r.Email, r.Granted, r.RecordedAt, r.Id }).ToListAsync();
        var bySubject = records.GroupBy(r => r.SubjectType + ":" + r.SubjectId).ToDictionary(g => g.Key, g => g.OrderBy(r => r.RecordedAt).ThenBy(r => r.Id).Last().Granted);
        var byEmail = records.Where(r => r.Email != null).GroupBy(r => r.Email!).ToDictionary(g => g.Key, g => g.OrderBy(r => r.RecordedAt).ThenBy(r => r.Id).Last().Granted);
        foreach (var t in list)
        {
            var key = t.Type + ":" + t.Id;
            var email = t.Email?.Trim().ToLowerInvariant();
            bool? state = bySubject.TryGetValue(key, out var s) ? s : null;
            if (email != null && byEmail.TryGetValue(email, out var e) && !e) state = false;   // từ chối theo địa chỉ áp dụng cho mọi bản ghi cùng email
            if (state == false || (requireConsent && state != true)) blocked.Add(key);
        }
        return blocked;
    }
}

/// <summary>Ghi nhật ký truy xuất dữ liệu (xuất file, xem thông tin bị che, xuất dữ liệu chủ thể)</summary>
public static class DataAccessLog
{
    public const string Type = "DataAccess";
    public static void Write(CrmDbContext db, string action, string title, int? rows = null, string? detail = null)
    {
        var changes = new List<AuditChange>();
        if (rows.HasValue) changes.Add(new AuditChange(I18n.T("Số dòng"), null, rows.Value.ToString()));
        if (!string.IsNullOrEmpty(detail)) changes.Add(new AuditChange(I18n.T("Chi tiết"), null, detail));
        AuditTrail.Write(db, Type, 0, action, title, changes);
    }

    public static string ActionLabel(string a) => I18n.T(a switch
    {
        "Export" => "Xuất file", "Reveal" => "Xem thông tin bị che", "DsrExport" => "Xuất dữ liệu chủ thể", "Anonymize" => "Ẩn danh hoá", "ApiKey" => "Khóa API", _ => a
    });
}

/// <summary>Xuất dữ liệu chủ thể, ẩn danh hoá (xóa dữ liệu cá nhân), chính sách lưu trữ, yêu cầu của chủ thể</summary>
public class PrivacyService
{
    private readonly CrmDbContext _db;
    private readonly SettingsStore _settings;
    private readonly NotificationService _notify;
    public PrivacyService(CrmDbContext db, SettingsStore settings, NotificationService notify) { _db = db; _settings = settings; _notify = notify; }

    public Task<PrivacySettings> SettingsAsync() => _settings.GetAsync<PrivacySettings>(PrivacySettings.Key);
    public Task SaveSettingsAsync(PrivacySettings s) => _settings.SaveAsync(PrivacySettings.Key, s);

    public static readonly string[] SubjectTypes = { nameof(Contact), nameof(Lead), nameof(Customer) };

    /// <summary>Tên hiển thị + email của chủ thể (bỏ qua phạm vi đơn vị)</summary>
    public async Task<(string Name, string? Email, string? Phone, DateTime? AnonymizedAt)?> SubjectAsync(string type, int id) => type switch
    {
        nameof(Contact) => await _db.Contacts.IgnoreQueryFilters().Where(x => x.Id == id).Select(x => new { x.FullName, x.Email, x.Phone, x.AnonymizedAt }).FirstOrDefaultAsync() is { } c ? (c.FullName, c.Email, c.Phone, c.AnonymizedAt) : null,
        nameof(Lead) => await _db.Leads.IgnoreQueryFilters().Where(x => x.Id == id).Select(x => new { x.FullName, x.Email, x.Phone, x.AnonymizedAt }).FirstOrDefaultAsync() is { } l ? (l.FullName, l.Email, l.Phone, l.AnonymizedAt) : null,
        nameof(Customer) => await _db.Customers.IgnoreQueryFilters().Where(x => x.Id == id).Select(x => new { x.Name, x.Email, x.Phone, x.AnonymizedAt }).FirstOrDefaultAsync() is { } k ? (k.Name, k.Email, k.Phone, k.AnonymizedAt) : null,
        _ => null
    };

    /// <summary>Bản sao dữ liệu cá nhân của chủ thể (JSON) – phục vụ yêu cầu xem / nhận bản sao</summary>
    public async Task<string> ExportAsync(string type, int id)
    {
        var data = new Dictionary<string, object?>();
        string? email = null;
        int? customerId = null;
        switch (type)
        {
            case nameof(Contact):
                var c = await _db.Contacts.IgnoreQueryFilters().AsNoTracking().Include(x => x.Customer).FirstAsync(x => x.Id == id);
                email = c.Email; customerId = c.CustomerId;
                data["subject"] = new { c.Id, c.FullName, c.JobTitle, Customer = c.Customer?.Name, c.Email, c.Phone, c.BirthDate, c.Notes, c.CreatedAt };
                data["activities"] = await _db.Activities.IgnoreQueryFilters().AsNoTracking().Where(a => a.ContactId == id).OrderBy(a => a.DueDate)
                    .Select(a => new { Type = a.Type.ToString(), a.Subject, a.DueDate, Status = a.Status.ToString(), a.Description }).ToListAsync();
                data["tickets"] = await _db.Tickets.IgnoreQueryFilters().AsNoTracking().Where(t => t.ContactId == id)
                    .Select(t => new { t.Number, t.Subject, Status = t.Status.ToString(), t.CreatedAt }).ToListAsync();
                data["npsResponses"] = await _db.NpsResponses.AsNoTracking().Where(r => r.ContactId == id).Select(r => new { r.Score, r.Comment, r.SentAt, r.RespondedAt }).ToListAsync();
                data["campaigns"] = await _db.CampaignMembers.AsNoTracking().Where(m => m.ContactId == id).Select(m => new { Campaign = m.Campaign!.Name, Status = m.Status.ToString(), m.AddedAt }).ToListAsync();
                break;
            case nameof(Lead):
                var l = await _db.Leads.IgnoreQueryFilters().AsNoTracking().FirstAsync(x => x.Id == id);
                email = l.Email;
                data["subject"] = new { l.Id, l.FullName, l.Company, l.JobTitle, l.Email, l.Phone, Source = l.Source.ToString(), Status = l.Status.ToString(), l.Description,
                    l.UtmSource, l.UtmMedium, l.UtmCampaign, l.LandingPage, l.Referrer, l.ConsentAt, l.CreatedAt };
                data["activities"] = await _db.Activities.IgnoreQueryFilters().AsNoTracking().Where(a => a.LeadId == id).OrderBy(a => a.DueDate)
                    .Select(a => new { Type = a.Type.ToString(), a.Subject, a.DueDate, Status = a.Status.ToString(), a.Description }).ToListAsync();
                data["campaigns"] = await _db.CampaignMembers.AsNoTracking().Where(m => m.LeadId == id).Select(m => new { Campaign = m.Campaign!.Name, Status = m.Status.ToString(), m.AddedAt }).ToListAsync();
                break;
            case nameof(Customer):
                var k = await _db.Customers.IgnoreQueryFilters().AsNoTracking().FirstAsync(x => x.Id == id);
                email = k.Email; customerId = id;
                data["subject"] = new { k.Id, k.Code, k.Name, Type = k.Type.ToString(), Kind = k.Kind.ToString(), Gender = k.Gender?.ToString(), k.BirthDate, k.IdNumber, k.TaxCode, k.Phone, k.Email, k.Website, k.Address, k.City, k.Description, k.CreatedAt };
                data["contacts"] = await _db.Contacts.IgnoreQueryFilters().AsNoTracking().Where(x => x.CustomerId == id).Select(x => new { x.FullName, x.JobTitle, x.Email, x.Phone, x.BirthDate }).ToListAsync();
                data["opportunities"] = await _db.Opportunities.IgnoreQueryFilters().AsNoTracking().Where(o => o.CustomerId == id).Select(o => new { o.Name, Stage = o.Stage.ToString(), o.Amount, o.CreatedAt }).ToListAsync();
                data["contracts"] = await _db.Contracts.IgnoreQueryFilters().AsNoTracking().Where(o => o.CustomerId == id).Select(o => new { o.Number, o.Title, Status = o.Status.ToString(), o.Total, o.SignDate }).ToListAsync();
                data["invoices"] = await _db.Invoices.IgnoreQueryFilters().AsNoTracking().Where(o => o.CustomerId == id).Select(o => new { o.Symbol, o.Number, o.InvoiceDate, o.Total, o.PaidAmount, Status = o.Status.ToString() }).ToListAsync();
                data["tickets"] = await _db.Tickets.IgnoreQueryFilters().AsNoTracking().Where(t => t.CustomerId == id).Select(t => new { t.Number, t.Subject, Status = t.Status.ToString(), t.CreatedAt }).ToListAsync();
                data["loyalty"] = await _db.LoyaltyTransactions.AsNoTracking().Where(t => t.CustomerId == id).Select(t => new { Type = t.Type.ToString(), t.Points, t.Description, t.CreatedAt }).ToListAsync();
                break;
            default: throw new ArgumentException(type);
        }
        // Trao đổi đa kênh: danh tính trên các kênh và tin nhắn
        var idq = InboxIdentities(type, id);
        data["channelIdentities"] = await idq.AsNoTracking().Select(i => new { Channel = i.Channel.ToString(), i.DisplayName, i.Email, i.Phone, i.CreatedAt, i.LastSeenAt }).ToListAsync();
        var identityIds = idq.Select(i => i.Id);
        data["conversations"] = await _db.Conversations.AsNoTracking().Where(c => identityIds.Contains(c.IdentityId)).OrderBy(c => c.CreatedAt)
            .Select(c => new
            {
                c.Number, Channel = c.Channel.ToString(), c.Subject, Status = c.Status.ToString(), c.CreatedAt,
                Messages = c.Messages.Where(m => m.Direction == MessageDirection.Inbound || m.Direction == MessageDirection.Outbound).OrderBy(m => m.Id)
                    .Select(m => new { Direction = m.Direction.ToString(), m.Body, m.CreatedAt }).ToList()
            }).ToListAsync();
        if (!string.IsNullOrWhiteSpace(email))
            data["emailsSent"] = await _db.EmailMessages.AsNoTracking().Where(m => m.To.Contains(email)).OrderBy(m => m.CreatedAt).Select(m => new { m.Subject, m.CreatedAt, m.SentAt }).ToListAsync();
        data["consents"] = await _db.ConsentRecords.AsNoTracking().Where(r => r.SubjectType == type && r.SubjectId == id || (email != null && r.Email == email.ToLower()))
            .OrderBy(r => r.RecordedAt).Select(r => new { Purpose = r.Purpose.ToString(), r.Granted, Source = r.Source.ToString(), r.Evidence, r.RecordedAt }).ToListAsync();
        var defs = await _db.CustomFieldDefs.AsNoTracking().Where(f => f.EntityType == type).Select(f => new { f.Id, f.Label }).ToListAsync();
        if (defs.Count > 0)
        {
            var ids = defs.Select(d => d.Id).ToList();
            var vals = await _db.CustomFieldValues.AsNoTracking().Where(v => ids.Contains(v.FieldId) && v.EntityId == id).ToListAsync();
            data["customFields"] = vals.Select(v => new { Field = defs.First(d => d.Id == v.FieldId).Label, v.Value });
        }
        data["exportedAt"] = DateTime.Now;
        return JsonSerializer.Serialize(data, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    /// <summary>
    /// Ẩn danh hoá: xóa thông tin định danh (tên, email, điện thoại, ngày sinh, ghi chú, trường tùy biến...) của chủ thể và các bản sao
    /// trong danh sách chiến dịch, email đã gửi, khảo sát, nhật ký thay đổi. Chứng từ kế toán (hợp đồng, hoá đơn, phiếu thu) được giữ theo quy định lưu trữ.
    /// </summary>
    public async Task<bool> AnonymizeAsync(string type, int id, string reason)
    {
        var label = $"[{I18n.T("Đã ẩn danh")}] #{id}";
        var emails = new List<string>();
        var suppress = _db.SuppressAudit;
        _db.SuppressAudit = true;   // không ghi giá trị cũ (dữ liệu cá nhân) vào nhật ký thay đổi
        try
        {
            switch (type)
            {
                case nameof(Contact):
                {
                    var c = await _db.Contacts.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id);
                    if (c == null || c.AnonymizedAt != null) return false;
                    if (!string.IsNullOrWhiteSpace(c.Email)) emails.Add(c.Email);
                    c.FullName = label; c.JobTitle = null; c.Email = null; c.Phone = null; c.BirthDate = null; c.Notes = null;
                    c.PortalEnabled = false; c.PortalPasswordHash = null; c.IsPrimary = false; c.AnonymizedAt = DateTime.Now;
                    await _db.CampaignMembers.Where(m => m.ContactId == id).ExecuteUpdateAsync(s => s.SetProperty(m => m.FullName, label).SetProperty(m => m.Email, (string?)null).SetProperty(m => m.Phone, (string?)null));
                    await _db.NpsResponses.Where(r => r.ContactId == id).ExecuteUpdateAsync(s => s.SetProperty(r => r.Email, "anonymized@invalid").SetProperty(r => r.Comment, (string?)null));
                    break;
                }
                case nameof(Lead):
                {
                    var l = await _db.Leads.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id);
                    if (l == null || l.AnonymizedAt != null) return false;
                    if (!string.IsNullOrWhiteSpace(l.Email)) emails.Add(l.Email);
                    l.FullName = label; l.JobTitle = null; l.Email = null; l.Phone = null; l.Description = null; l.LandingPage = null; l.Referrer = null; l.AnonymizedAt = DateTime.Now;
                    await _db.CampaignMembers.Where(m => m.LeadId == id).ExecuteUpdateAsync(s => s.SetProperty(m => m.FullName, label).SetProperty(m => m.Email, (string?)null).SetProperty(m => m.Phone, (string?)null));
                    break;
                }
                case nameof(Customer):
                {
                    var k = await _db.Customers.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id);
                    if (k == null || k.AnonymizedAt != null) return false;
                    if (!string.IsNullOrWhiteSpace(k.Email)) emails.Add(k.Email);
                    k.Name = $"[{I18n.T("Đã ẩn danh")}] {k.Code}"; k.Gender = null; k.BirthDate = null; k.IdNumber = null; k.TaxCode = null; k.Phone = null; k.Email = null; k.Website = null; k.Address = null; k.Description = null;
                    k.AnonymizedAt = DateTime.Now;
                    await _db.CampaignMembers.Where(m => m.CustomerId == id && m.ContactId == null).ExecuteUpdateAsync(s => s.SetProperty(m => m.FullName, k.Name).SetProperty(m => m.Email, (string?)null).SetProperty(m => m.Phone, (string?)null));
                    await _db.SaveChangesAsync();
                    // Người liên hệ của khách hàng cũng là dữ liệu cá nhân
                    foreach (var cid in await _db.Contacts.IgnoreQueryFilters().Where(x => x.CustomerId == id && x.AnonymizedAt == null).Select(x => x.Id).ToListAsync())
                        await AnonymizeAsync(nameof(Contact), cid, reason);
                    break;
                }
                default: return false;
            }
            // Bản sao dữ liệu cá nhân ở nơi khác
            foreach (var e in emails.Select(x => x.Trim()).Distinct())
            {
                var lower = e.ToLowerInvariant();
                await _db.EmailMessages.Where(m => m.To == e || m.To == lower).ExecuteUpdateAsync(s => s.SetProperty(m => m.To, "(anonymized)").SetProperty(m => m.Body, ""));
                await _db.Tickets.IgnoreQueryFilters().Where(t => t.ReporterEmail == e).ExecuteUpdateAsync(s => s.SetProperty(t => t.ReporterEmail, (string?)null));
                await _db.ConsentRecords.Where(r => r.Email == lower).ExecuteUpdateAsync(s => s.SetProperty(r => r.Email, (string?)null));
            }
            var fieldIds = await _db.CustomFieldDefs.Where(f => f.EntityType == type).Select(f => f.Id).ToListAsync();
            if (fieldIds.Count > 0) await _db.CustomFieldValues.Where(v => fieldIds.Contains(v.FieldId) && v.EntityId == id).ExecuteDeleteAsync();
            await _db.AuditLogs.Where(a => a.EntityType == type && a.EntityId == id).ExecuteUpdateAsync(s => s.SetProperty(a => a.Changes, (string?)null).SetProperty(a => a.Title, label));
            // Tin nhắn và danh tính trên các kênh (giữ cuộc trò chuyện để thống kê, xoá nội dung và thông tin định danh)
            var anonIds = await InboxIdentities(type, id).Select(i => i.Id).ToListAsync();
            if (anonIds.Count > 0)
            {
                var redacted = "[" + I18n.T("Đã ẩn danh") + "]";
                await _db.ConversationMessages.Where(m => anonIds.Contains(m.Conversation!.IdentityId) && m.Direction != MessageDirection.System)
                    .ExecuteUpdateAsync(s => s.SetProperty(m => m.Body, redacted).SetProperty(m => m.AuthorName, (string?)null));
                await _db.Conversations.Where(c => anonIds.Contains(c.IdentityId)).ExecuteUpdateAsync(s => s.SetProperty(c => c.Subject, (string?)null));
                // ExternalId phải duy nhất theo kênh: thay bằng "anon:{Id}"
                await _db.ChannelIdentities.Where(i => anonIds.Contains(i.Id)).ExecuteUpdateAsync(s => s
                    .SetProperty(i => i.ExternalId, i => "anon:" + i.Id).SetProperty(i => i.DisplayName, redacted).SetProperty(i => i.Email, (string?)null).SetProperty(i => i.Phone, (string?)null));
            }
            // Thoát các hành trình đang chạy
            var stamp = DateTime.Now;
            await _db.JourneyEnrollments.Where(x => x.SubjectType == type && x.SubjectId == id && x.Status == EnrollmentStatus.Active)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, EnrollmentStatus.Exited).SetProperty(x => x.FinishedAt, stamp).SetProperty(x => x.ExitReason, I18n.T("Dữ liệu đã ẩn danh hoá")));
            await _db.SaveChangesAsync();
        }
        finally { _db.SuppressAudit = suppress; }
        AuditTrail.Write(_db, type, id, "Anonymize", label, new[] { new AuditChange(I18n.T("Lý do"), null, reason) });
        await _db.SaveChangesAsync();
        return true;
    }

    /// <summary>Danh tính trên các kênh thuộc chủ thể (khách hàng gồm cả danh tính gắn trực tiếp; người liên hệ / lead theo Id)</summary>
    private IQueryable<ChannelIdentity> InboxIdentities(string type, int id) => type switch
    {
        nameof(Contact) => _db.ChannelIdentities.Where(i => i.ContactId == id),
        nameof(Lead) => _db.ChannelIdentities.Where(i => i.LeadId == id),
        nameof(Customer) => _db.ChannelIdentities.Where(i => i.CustomerId == id && i.ContactId == null),
        _ => _db.ChannelIdentities.Where(i => false)
    };

    /// <summary>Chính sách lưu trữ: ẩn danh hoá lead không chuyển đổi và không có hoạt động quá N tháng. Trả về số lead đã xử lý.</summary>
    public async Task<int> ApplyRetentionAsync(CancellationToken ct = default)
    {
        var s = await SettingsAsync();
        if (!s.RetentionEnabled || s.LeadRetentionMonths < 6) return 0;
        var cutoff = DateTime.Now.AddMonths(-s.LeadRetentionMonths);
        var ids = await _db.Leads.IgnoreQueryFilters()
            .Where(l => l.AnonymizedAt == null && l.Status != LeadStatus.Converted && l.CreatedAt < cutoff
                && !_db.Activities.IgnoreQueryFilters().Any(a => a.LeadId == l.Id && a.DueDate >= cutoff))
            .OrderBy(l => l.Id).Select(l => l.Id).Take(500).ToListAsync(ct);
        var n = 0;
        foreach (var id in ids)
            if (await AnonymizeAsync(nameof(Lead), id, I18n.T("Chính sách lưu trữ: quá {0} tháng không chuyển đổi", s.LeadRetentionMonths))) n++;
        return n;
    }

    /// <summary>Nhắc yêu cầu của chủ thể dữ liệu sắp / đã quá hạn (mỗi ngày một lần)</summary>
    public async Task<int> RemindDueRequestsAsync(CancellationToken ct = default)
    {
        var soon = DateTime.Now.AddHours(24);
        var due = await _db.DataSubjectRequests.AsNoTracking().Where(r => (r.Status == DsrStatus.New || r.Status == DsrStatus.InProgress) && r.DueAt <= soon).ToListAsync(ct);
        if (due.Count == 0) return 0;
        var admins = await _db.Users.AsNoTracking().Where(u => u.Role == AppRoles.Admin && u.IsActive).Select(u => u.Id).ToListAsync(ct);
        foreach (var r in due)
        {
            var text = r.DueAt < DateTime.Now
                ? I18n.T("Yêu cầu dữ liệu cá nhân {0} ({1}) đã quá hạn xử lý", r.Number, r.RequesterName)
                : I18n.T("Yêu cầu dữ liệu cá nhân {0} ({1}) đến hạn lúc {2}", r.Number, r.RequesterName, r.DueAt.ToString("dd/MM HH:mm"));
            foreach (var u in (r.AssignedToId.HasValue ? new List<int> { r.AssignedToId.Value } : admins))
                _notify.Add(u, "alert", text, $"/Privacy/Request/{r.Id}", key: $"dsr-due:{r.Id}:{DateTime.Today:yyyyMMdd}");
        }
        await _db.SaveChangesAsync(ct);
        return due.Count;
    }

    public async Task<string> NextNumberAsync()
    {
        var prefix = $"DSR-{DateTime.Today:yyyy}-";
        var n = await _db.DataSubjectRequests.CountAsync(x => x.Number.StartsWith(prefix)) + 1;
        string no;
        do no = $"{prefix}{n++:0000}"; while (await _db.DataSubjectRequests.AnyAsync(x => x.Number == no));
        return no;
    }
}

/// <summary>Che số điện thoại / email trên giao diện theo cấu hình bảo vệ dữ liệu (dùng trong view: @Mask.Phone(...))</summary>
public class PrivacyMask
{
    private readonly SettingsStore _settings;
    private readonly IHttpContextAccessor _http;
    private bool? _masked;
    public PrivacyMask(SettingsStore settings, IHttpContextAccessor http) { _settings = settings; _http = http; }

    public bool Masked
    {
        get
        {
            if (_masked.HasValue) return _masked.Value;
            var user = _http.HttpContext?.User;
            var s = _settings.GetAsync<PrivacySettings>(PrivacySettings.Key).GetAwaiter().GetResult();
            var role = user?.FindFirstValue(ClaimTypes.Role) ?? "";
            _masked = s.MaskEnabled && role != AppRoles.Admin && !s.UnmaskedRoles.Contains(role);
            return _masked.Value;
        }
    }

    public static string MaskPhone(string v)
    {
        var digits = new string(v.Where(char.IsDigit).ToArray());
        return digits.Length <= 3 ? "•••" : "••••••" + digits[^3..];
    }

    public static string MaskEmail(string v)
    {
        var at = v.IndexOf('@');
        if (at <= 0) return "•••";
        return v[0] + "•••" + v[at..];
    }

    private static IHtmlContent Span(string type, int id, string kind, string masked) =>
        new HtmlString($"<span class=\"pii-masked\" data-pii-key=\"{type}:{id}\" data-pii-kind=\"{kind}\">{WebUtility.HtmlEncode(masked)}</span>"
            + $"<button type=\"button\" class=\"pii-reveal\" data-type=\"{type}\" data-id=\"{id}\" title=\"{WebUtility.HtmlEncode(I18n.T("Hiện thông tin (có ghi nhật ký)"))}\">{Icons.Icon("key")}</button>");

    /// <summary>Số điện thoại: liên kết tel: khi không che; che kèm nút "Hiện"</summary>
    public IHtmlContent Phone(string? value, string type, int id, bool link = true)
    {
        if (string.IsNullOrWhiteSpace(value)) return HtmlString.Empty;
        if (!Masked) return new HtmlString(link ? $"<a href=\"tel:{WebUtility.HtmlEncode(value)}\">{WebUtility.HtmlEncode(value)}</a>" : WebUtility.HtmlEncode(value));
        return Span(type, id, "phone", MaskPhone(value));
    }

    public static string MaskIdNumber(string v) => v.Length <= 3 ? "•••" : "••••••" + v[^3..];

    /// <summary>Số CCCD / hộ chiếu: che như SĐT, bấm "Hiện" để xem (có ghi nhật ký)</summary>
    public IHtmlContent IdNumber(string? value, string type, int id)
    {
        if (string.IsNullOrWhiteSpace(value)) return HtmlString.Empty;
        return Masked ? Span(type, id, "id", MaskIdNumber(value)) : new HtmlString(WebUtility.HtmlEncode(value));
    }

    public IHtmlContent Email(string? value, string type, int id, bool link = true)
    {
        if (string.IsNullOrWhiteSpace(value)) return HtmlString.Empty;
        if (!Masked) return new HtmlString(link ? $"<a href=\"mailto:{WebUtility.HtmlEncode(value)}\">{WebUtility.HtmlEncode(value)}</a>" : WebUtility.HtmlEncode(value));
        return Span(type, id, "email", MaskEmail(value));
    }
}

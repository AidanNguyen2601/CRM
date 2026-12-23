using System.Text.Json;
using System.Text.RegularExpressions;
using CRM.Web.Data;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Infrastructure;

/// <summary>Bộ lọc phân khúc của hành trình (lưu JSON trong Journey.SegmentJson)</summary>
public class JourneySegment
{
    /// <summary>Contact | Lead | Customer</summary>
    public string Subject { get; set; } = nameof(Contact);
    public CustomerType? CustomerType { get; set; }
    public string? Industry { get; set; }
    public string? City { get; set; }
    public int? TagId { get; set; }
    public int? TierId { get; set; }
    public int? OwnerId { get; set; }
    public int? MinHealth { get; set; }
    public int? MaxHealth { get; set; }
    public bool PrimaryOnly { get; set; }
    public LeadStatus? LeadStatus { get; set; }
    public LeadSource? LeadSource { get; set; }
    public int? MinScore { get; set; }
    public RfmSegment? RfmSegment { get; set; }

    public static JourneySegment Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try { return JsonSerializer.Deserialize<JourneySegment>(json) ?? new(); } catch { return new(); }
    }
}

/// <summary>Người nhận đã xác định của một đối tượng trong hành trình</summary>
public record JourneyRecipient(string Type, int Id, string Name, string? Email, int? OwnerId, int? CustomerId, string? CustomerName, int? ContactId, int? LeadId);

/// <summary>Đưa đối tượng vào hành trình và chạy từng bước (email, chờ, điều kiện, giao việc, thông báo, gắn nhãn)</summary>
public class JourneyService
{
    private const int MaxEnrollPerRun = 500;
    private readonly CrmDbContext _db;
    private readonly EmailService _mail;
    private readonly NotificationService _notify;
    private readonly ConsentService _consent;
    private readonly SettingsStore _settings;
    private readonly IDataProtector _track;
    private readonly LoyaltyService _loyalty;
    private readonly VoucherService _vouchers;

    public JourneyService(CrmDbContext db, EmailService mail, NotificationService notify, ConsentService consent, SettingsStore settings, IDataProtectionProvider dp, LoyaltyService loyalty, VoucherService vouchers)
    {
        _db = db; _mail = mail; _notify = notify; _consent = consent; _settings = settings; _track = dp.CreateProtector("CRM.Track"); _loyalty = loyalty; _vouchers = vouchers;
    }

    public string Token(string payload) => _track.Protect(payload);
    public string? ReadToken(string? token)
    {
        if (string.IsNullOrEmpty(token)) return null;
        try { return _track.Unprotect(token); } catch { return null; }
    }

    // ================== Ứng viên vào hành trình ==================

    /// <summary>Danh sách đối tượng (Type, Id) thỏa điều kiện vào của hành trình</summary>
    public async Task<List<(string Type, int Id, int? CustomerId)>> CandidatesAsync(Journey j, CancellationToken ct = default)
    {
        var today = DateTime.Today;
        var since = j.ActivatedAt ?? DateTime.Now;
        switch (j.Entry)
        {
            case JourneyEntry.Segment:
                return await SegmentAsync(JourneySegment.Parse(j.SegmentJson), ct);
            case JourneyEntry.LeadCreated:
                return (await _db.Leads.IgnoreQueryFilters().Where(l => l.CreatedAt >= since && l.AnonymizedAt == null && l.Email != null && l.Email != ""
                        && l.Status != LeadStatus.Converted && l.Status != LeadStatus.Unqualified)
                    .Select(l => l.Id).Take(MaxEnrollPerRun).ToListAsync(ct)).Select(id => (nameof(Lead), id, (int?)null)).ToList();
            case JourneyEntry.NewCustomer:
            {
                var ids = await _db.Contracts.IgnoreQueryFilters().Where(c => c.CustomerId != null && c.SignDate != null && c.Status != ContractStatus.Draft && c.Status != ContractStatus.Cancelled)
                    .GroupBy(c => c.CustomerId!.Value).Where(g => g.Min(c => c.SignDate) >= since.Date).Select(g => g.Key).Take(MaxEnrollPerRun).ToListAsync(ct);
                return ids.Select(id => (nameof(Customer), id, (int?)id)).ToList();
            }
            case JourneyEntry.ContactBirthday:
                return (await _db.Contacts.IgnoreQueryFilters().Where(c => c.BirthDate != null && c.BirthDate.Value.Month == today.Month && c.BirthDate.Value.Day == today.Day
                        && c.AnonymizedAt == null && c.Email != null && c.Email != "")
                    .Select(c => new { c.Id, c.CustomerId }).Take(MaxEnrollPerRun).ToListAsync(ct)).Select(c => (nameof(Contact), c.Id, c.CustomerId)).ToList();
            case JourneyEntry.CustomerBirthday:
            {
                // Sinh nhật rơi vào ngày (hôm nay + N ngày); 29/2 tính vào 28/2 năm không nhuận. Không bắt buộc email: bước giao việc / tặng điểm vẫn chạy
                var day = today.AddDays(Math.Clamp(j.EntryDays, 0, 30));
                var keys = new List<int> { day.Month * 100 + day.Day };
                if (day.Month == 2 && day.Day == 28 && !DateTime.IsLeapYear(day.Year)) keys.Add(229);
                var ids = await _db.Customers.IgnoreQueryFilters().Where(c => c.Kind == CustomerKind.Individual && c.BirthDate != null && c.AnonymizedAt == null
                        && c.Type != CustomerType.Inactive && keys.Contains(c.BirthDate.Value.Month * 100 + c.BirthDate.Value.Day))
                    .Select(c => c.Id).Take(MaxEnrollPerRun).ToListAsync(ct);
                return ids.Select(id => (nameof(Customer), id, (int?)id)).ToList();
            }
            case JourneyEntry.ContractExpiring:
            {
                var until = today.AddDays(Math.Max(1, j.EntryDays));
                var ids = await _db.Contracts.IgnoreQueryFilters().Where(c => c.CustomerId != null && c.Status == ContractStatus.Active && c.EndDate != null && c.EndDate >= today && c.EndDate <= until)
                    .Select(c => c.CustomerId!.Value).Distinct().Take(MaxEnrollPerRun).ToListAsync(ct);
                return ids.Select(id => (nameof(Customer), id, (int?)id)).ToList();
            }
            case JourneyEntry.NoPurchase:
            {
                var cutoff = today.AddDays(-Math.Max(1, j.EntryDays));
                var ids = await _db.Invoices.IgnoreQueryFilters().Where(i => i.CustomerId != null && (i.Status == InvoiceStatus.Issued || i.Status == InvoiceStatus.PartiallyPaid || i.Status == InvoiceStatus.Paid))
                    .GroupBy(i => i.CustomerId!.Value).Where(g => g.Max(i => i.InvoiceDate) < cutoff).Select(g => g.Key).Take(MaxEnrollPerRun).ToListAsync(ct);
                return ids.Select(id => (nameof(Customer), id, (int?)id)).ToList();
            }
            case JourneyEntry.PointsExpiring:
            {
                var until = today.AddDays(Math.Max(1, j.EntryDays));
                var ids = await _db.LoyaltyTransactions.Where(t => t.Remaining > 0 && t.ExpiresAt != null && t.ExpiresAt >= today && t.ExpiresAt <= until)
                    .Select(t => t.CustomerId).Distinct().Take(MaxEnrollPerRun).ToListAsync(ct);
                return ids.Select(id => (nameof(Customer), id, (int?)id)).ToList();
            }
        }
        return new();
    }

    private async Task<List<(string, int, int?)>> SegmentAsync(JourneySegment s, CancellationToken ct)
    {
        IQueryable<Customer> Customers()
        {
            var q = _db.Customers.IgnoreQueryFilters().Where(c => c.AnonymizedAt == null);
            if (s.CustomerType.HasValue) q = q.Where(c => c.Type == s.CustomerType);
            if (!string.IsNullOrWhiteSpace(s.Industry)) q = q.Where(c => c.Industry == s.Industry);
            if (!string.IsNullOrWhiteSpace(s.City)) q = q.Where(c => c.City == s.City);
            if (s.TierId.HasValue) q = q.Where(c => c.LoyaltyTierId == s.TierId);
            if (s.OwnerId.HasValue) q = q.Where(c => c.OwnerId == s.OwnerId);
            if (s.MinHealth.HasValue) q = q.Where(c => c.HealthScore >= s.MinHealth);
            if (s.MaxHealth.HasValue) q = q.Where(c => c.HealthScore <= s.MaxHealth);
            if (s.RfmSegment.HasValue) q = q.Where(c => c.RfmSegment == s.RfmSegment);
            if (s.TagId.HasValue) q = q.Where(c => _db.EntityTags.Any(t => t.TagId == s.TagId && t.EntityType == nameof(Customer) && t.EntityId == c.Id));
            return q;
        }
        switch (s.Subject)
        {
            case nameof(Lead):
            {
                var q = _db.Leads.IgnoreQueryFilters().Where(l => l.AnonymizedAt == null && l.Email != null && l.Email != "");
                q = s.LeadStatus.HasValue ? q.Where(l => l.Status == s.LeadStatus) : q.Where(l => l.Status != LeadStatus.Converted && l.Status != LeadStatus.Unqualified);
                if (s.LeadSource.HasValue) q = q.Where(l => l.Source == s.LeadSource);
                if (s.MinScore.HasValue) q = q.Where(l => l.Score >= s.MinScore);
                if (s.OwnerId.HasValue) q = q.Where(l => l.OwnerId == s.OwnerId);
                if (s.TagId.HasValue) q = q.Where(l => _db.EntityTags.Any(t => t.TagId == s.TagId && t.EntityType == nameof(Lead) && t.EntityId == l.Id));
                return (await q.Select(l => l.Id).Take(5000).ToListAsync(ct)).Select(id => (nameof(Lead), id, (int?)null)).ToList();
            }
            case nameof(Customer):
                return (await Customers().Where(c => c.Email != null && c.Email != "").Select(c => c.Id).Take(5000).ToListAsync(ct)).Select(id => (nameof(Customer), id, (int?)id)).ToList();
            default:
            {
                var ids = Customers().Select(c => c.Id);
                var q = _db.Contacts.IgnoreQueryFilters().Where(c => c.AnonymizedAt == null && c.Email != null && c.Email != "" && c.CustomerId != null && ids.Contains(c.CustomerId.Value));
                if (s.PrimaryOnly) q = q.Where(c => c.IsPrimary);
                return (await q.Select(c => new { c.Id, c.CustomerId }).Take(5000).ToListAsync(ct)).Select(c => (nameof(Contact), c.Id, c.CustomerId)).ToList();
            }
        }
    }

    /// <summary>Đưa ứng viên mới vào các hành trình đang chạy. Trả về số đối tượng mới.</summary>
    public async Task<int> EnrollAsync(CancellationToken ct = default)
    {
        var journeys = await _db.Journeys.Where(j => j.Status == JourneyStatus.Active).ToListAsync(ct);
        var total = 0;
        foreach (var j in journeys) total += await EnrollAsync(j, ct);
        return total;
    }

    public async Task<int> EnrollAsync(Journey j, CancellationToken ct = default)
    {
        if (!await _db.JourneySteps.AnyAsync(s => s.JourneyId == j.Id, ct)) return 0;
        var candidates = await CandidatesAsync(j, ct);
        if (candidates.Count == 0) return 0;
        var existing = (await _db.JourneyEnrollments.AsNoTracking().Where(e => e.JourneyId == j.Id)
                .Select(e => new { e.SubjectType, e.SubjectId, e.Status, e.EnrolledAt }).ToListAsync(ct))
            .GroupBy(e => e.SubjectType + ":" + e.SubjectId)
            .ToDictionary(g => g.Key, g => (Active: g.Any(e => e.Status == EnrollmentStatus.Active), Last: g.Max(e => e.EnrolledAt)));
        var now = DateTime.Now;
        var n = 0;
        foreach (var (type, id, customerId) in candidates)
        {
            if (n >= MaxEnrollPerRun) break;
            if (existing.TryGetValue(type + ":" + id, out var ex))
            {
                if (ex.Active) continue;
                // Sinh nhật: mỗi năm một lần; còn lại theo cấu hình "cho vào lại"
                var birthday = j.Entry is JourneyEntry.ContactBirthday or JourneyEntry.CustomerBirthday;
                var gap = birthday ? 300 : j.ReentryDays;
                if (!birthday && !j.AllowReentry) continue;
                if ((now - ex.Last).TotalDays < Math.Max(1, gap)) continue;
            }
            _db.JourneyEnrollments.Add(new JourneyEnrollment { JourneyId = j.Id, SubjectType = type, SubjectId = id, CustomerId = customerId, StepPosition = 1, NextRunAt = now, EnrolledAt = now });
            n++;
        }
        if (n > 0) await _db.SaveChangesAsync(ct);
        return n;
    }

    // ================== Chạy bước ==================

    public async Task<JourneyRecipient?> RecipientAsync(string type, int id, CancellationToken ct = default)
    {
        switch (type)
        {
            case nameof(Lead):
                var l = await _db.Leads.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
                return l == null || l.AnonymizedAt != null ? null : new(type, id, l.FullName, l.Email, l.OwnerId, l.ConvertedCustomerId, l.Company, null, l.Id);
            case nameof(Contact):
                var c = await _db.Contacts.IgnoreQueryFilters().AsNoTracking().Include(x => x.Customer).FirstOrDefaultAsync(x => x.Id == id, ct);
                return c == null || c.AnonymizedAt != null ? null : new(type, id, c.FullName, c.Email, c.OwnerId ?? c.Customer?.OwnerId, c.CustomerId, c.Customer?.Name, c.Id, null);
            case nameof(Customer):
                var k = await _db.Customers.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
                if (k == null || k.AnonymizedAt != null) return null;
                var p = await _db.Contacts.IgnoreQueryFilters().AsNoTracking().Where(x => x.CustomerId == id && x.AnonymizedAt == null && x.Email != null && x.Email != "")
                    .OrderByDescending(x => x.IsPrimary).ThenBy(x => x.Id).FirstOrDefaultAsync(ct);
                return new(type, id, p?.FullName ?? k.Name, p?.Email ?? k.Email, k.OwnerId, k.Id, k.Name, p?.Id, null);
        }
        return null;
    }

    /// <summary>Chạy các đối tượng đến hạn. Trả về số bước đã thực hiện.</summary>
    public async Task<int> ProcessAsync(CancellationToken ct = default)
    {
        var now = DateTime.Now;
        var due = await _db.JourneyEnrollments.Include(e => e.Journey)
            .Where(e => e.Status == EnrollmentStatus.Active && e.NextRunAt <= now && e.Journey!.Status == JourneyStatus.Active)
            .OrderBy(e => e.NextRunAt).Take(200).ToListAsync(ct);
        if (due.Count == 0) return 0;
        var journeyIds = due.Select(e => e.JourneyId).Distinct().ToList();
        var steps = (await _db.JourneySteps.AsNoTracking().Where(s => journeyIds.Contains(s.JourneyId)).ToListAsync(ct))
            .GroupBy(s => s.JourneyId).ToDictionary(g => g.Key, g => g.OrderBy(s => s.Position).ToList());
        var privacy = await _settings.GetAsync<PrivacySettings>(PrivacySettings.Key);
        var smtp = await _mail.SettingsAsync();
        var loyalty = await _settings.GetAsync<LoyaltySettings>(LoyaltySettings.Key);
        var count = 0;
        foreach (var e in due)
        {
            var r = await RecipientAsync(e.SubjectType, e.SubjectId, ct);
            if (r == null) { Finish(e, EnrollmentStatus.Exited, I18n.T("Đối tượng không còn tồn tại hoặc đã ẩn danh hoá")); continue; }
            if (e.Journey!.ExitOnConversion && await ConvertedAsync(e, ct)) { Finish(e, EnrollmentStatus.Exited, I18n.T("Đã chuyển đổi / có cơ hội thắng")); continue; }
            var list = steps.GetValueOrDefault(e.JourneyId) ?? new();
            for (var guard = 0; guard < 25; guard++)
            {
                var step = list.FirstOrDefault(s => s.Position == e.StepPosition);
                if (step == null) { Finish(e, EnrollmentStatus.Completed, null); break; }
                count++;
                var stop = false;
                switch (step.Type)
                {
                    case JourneyStepType.SendEmail:
                    {
                        string note;
                        var blocked = await _consent.BlockedForEmailMarketingAsync(new[] { new ConsentService.Target(r.Type, r.Id, r.Email) }, privacy.RequireMarketingConsent);
                        if (blocked.Count > 0) { Finish(e, EnrollmentStatus.Exited, I18n.T("Đã rút đồng ý / chưa đồng ý nhận email tiếp thị")); stop = true; Log(e, step, null, I18n.T("Dừng: không có sự đồng ý nhận email")); break; }
                        if (string.IsNullOrWhiteSpace(r.Email)) note = I18n.T("Bỏ qua: không có email");
                        else
                        {
                            var msg = await SendEmailAsync(e, step, r, smtp, loyalty, ct);
                            e.LastEmailId = msg.Id;
                            note = I18n.T("Gửi tới {0}", r.Email);
                            Log(e, step, msg.Id, note);
                            e.StepPosition++;
                            break;
                        }
                        Log(e, step, null, note);
                        e.StepPosition++;
                        break;
                    }
                    case JourneyStepType.Wait:
                        e.StepPosition++;
                        var wait = TimeSpan.FromDays(Math.Max(0, step.WaitDays)) + TimeSpan.FromHours(Math.Max(0, step.WaitHours));
                        Log(e, step, null, I18n.T("Chờ tới {0}", (DateTime.Now + wait).ToString("dd/MM/yyyy HH:mm")));
                        if (wait > TimeSpan.Zero) { e.NextRunAt = DateTime.Now + wait; stop = true; }
                        break;
                    case JourneyStepType.Condition:
                    {
                        var ok = await ConditionAsync(e, step, r, loyalty, ct);
                        Log(e, step, null, ok ? I18n.T("Đúng → bước {0}", step.Position + 1) : step.ElseGoto is > 0 ? I18n.T("Sai → bước {0}", step.ElseGoto) : I18n.T("Sai → kết thúc"));
                        if (ok) e.StepPosition++;
                        else if (step.ElseGoto is > 0 && step.ElseGoto != step.Position) e.StepPosition = step.ElseGoto.Value;
                        else { Finish(e, EnrollmentStatus.Completed, I18n.T("Kết thúc theo điều kiện")); stop = true; }
                        break;
                    }
                    case JourneyStepType.CreateTask:
                    {
                        var owner = r.OwnerId;
                        if (owner.HasValue)
                        {
                            _db.Activities.Add(new Activity
                            {
                                Type = ActivityType.Task, Subject = Cut(EmailService.Merge(step.TaskTitle ?? I18n.T("Liên hệ {0}", r.Name), Vars(r, null, loyalty)), 200)!,
                                DueDate = DateTime.Today.AddDays(Math.Max(0, step.TaskDueDays)).AddHours(9), OwnerId = owner, CustomerId = r.CustomerId, ContactId = r.ContactId, LeadId = r.LeadId,
                                Priority = Priority.Normal, Status = ActivityStatus.Planned, Description = I18n.T("Tạo tự động từ hành trình \"{0}\"", e.Journey.Name), CreatedAt = DateTime.Now
                            });
                            _notify.Add(owner, "task", I18n.T("Việc mới từ hành trình \"{0}\": {1}", e.Journey.Name, r.Name), UrlOf(r));
                        }
                        Log(e, step, null, owner.HasValue ? I18n.T("Giao việc cho người phụ trách") : I18n.T("Bỏ qua: không có người phụ trách"));
                        e.StepPosition++;
                        break;
                    }
                    case JourneyStepType.Notify:
                        if (r.OwnerId.HasValue)
                            _notify.Add(r.OwnerId, "journey", EmailService.Merge(step.TaskTitle ?? I18n.T("{0} đang ở bước {1} của hành trình \"{2}\"", r.Name, step.Position, e.Journey.Name), Vars(r, null, loyalty)), UrlOf(r));
                        Log(e, step, null, I18n.T("Thông báo người phụ trách"));
                        e.StepPosition++;
                        break;
                    case JourneyStepType.AddPoints:
                    {
                        var points = Math.Clamp(step.ConditionValue ?? 0, 0, 100_000);
                        string note;
                        if (!loyalty.Enabled) note = I18n.T("Bỏ qua: chương trình khách hàng thân thiết đang tắt");
                        else if (r.Type != nameof(Customer) || r.CustomerId is not int cid) note = I18n.T("Bỏ qua: chỉ tặng điểm cho khách hàng");
                        else if (points <= 0) note = I18n.T("Bỏ qua: chưa nhập số điểm");
                        else
                        {
                            // Lưu luôn để bước email phía sau đọc được số điểm mới ({{DiemThuong}})
                            var res = await _loyalty.AdjustAsync(cid, points, I18n.T("Quà từ hành trình \"{0}\"", e.Journey.Name), null, ct);
                            note = res.Ok ? I18n.T("Tặng {0} điểm", points) : I18n.T("Không tặng được điểm: {0}", res.Error ?? "");
                        }
                        Log(e, step, null, note);
                        e.StepPosition++;
                        break;
                    }
                    case JourneyStepType.AddVoucher:
                    {
                        string note;
                        var promo = step.ConditionValue is int pid ? await _db.Promotions.FirstOrDefaultAsync(p => p.Id == pid, ct) : null;
                        if (r.CustomerId is not int cid) note = I18n.T("Bỏ qua: chỉ tặng voucher cho khách hàng");
                        else if (promo == null) note = I18n.T("Bỏ qua: chương trình khuyến mãi không còn tồn tại");
                        else if (!promo.IsRunning(DateTime.Today)) note = I18n.T("Bỏ qua: chương trình \"{0}\" không còn hiệu lực", promo.Name);
                        else
                        {
                            // Lưu luôn để bước email phía sau chèn được mã ({{MaVoucher}})
                            var v = await _vouchers.IssueAsync(promo, cid, null, e.JourneyId, ct: ct);
                            await _db.SaveChangesAsync(ct);
                            note = I18n.T("Tặng voucher {0}", v.Code);
                        }
                        Log(e, step, null, note);
                        e.StepPosition++;
                        break;
                    }
                    case JourneyStepType.AddTag:
                        if (step.TagId.HasValue && !await _db.EntityTags.AnyAsync(t => t.TagId == step.TagId && t.EntityType == r.Type && t.EntityId == r.Id, ct))
                            _db.EntityTags.Add(new EntityTag { TagId = step.TagId.Value, EntityType = r.Type, EntityId = r.Id });
                        Log(e, step, null, I18n.T("Gắn nhãn"));
                        e.StepPosition++;
                        break;
                }
                if (stop || e.Status != EnrollmentStatus.Active) break;
                if (list.All(s => s.Position != e.StepPosition)) { Finish(e, EnrollmentStatus.Completed, null); break; }
            }
        }
        await _db.SaveChangesAsync(ct);
        return count;
    }

    private static string UrlOf(JourneyRecipient r) => r.Type switch
    {
        nameof(Lead) => $"/Leads/Details/{r.Id}", nameof(Contact) => r.CustomerId.HasValue ? $"/Customers/Details/{r.CustomerId}" : "/Contacts", _ => $"/Customers/Details/{r.Id}"
    };

    private void Finish(JourneyEnrollment e, EnrollmentStatus status, string? reason)
    {
        e.Status = status; e.FinishedAt = DateTime.Now; e.NextRunAt = null; e.ExitReason = Cut(reason, 200);
        _db.JourneyLogs.Add(new JourneyLog { EnrollmentId = e.Id, JourneyId = e.JourneyId, Note = Cut(status == EnrollmentStatus.Completed ? I18n.T("Hoàn thành hành trình") : I18n.T("Thoát: {0}", reason), 300), At = DateTime.Now });
    }

    private void Log(JourneyEnrollment e, JourneyStep s, int? emailId, string note) =>
        _db.JourneyLogs.Add(new JourneyLog { EnrollmentId = e.Id, JourneyId = e.JourneyId, StepId = s.Id, StepType = s.Type, EmailMessageId = emailId, Note = Cut(note, 300), At = DateTime.Now });

    private async Task<bool> ConvertedAsync(JourneyEnrollment e, CancellationToken ct)
    {
        if (e.SubjectType == nameof(Lead))
            return await _db.Leads.IgnoreQueryFilters().AnyAsync(l => l.Id == e.SubjectId && l.Status == LeadStatus.Converted && l.ConvertedAt >= e.EnrolledAt, ct);
        var cid = e.CustomerId;
        return cid.HasValue && await _db.Opportunities.IgnoreQueryFilters().AnyAsync(o => o.CustomerId == cid && o.Stage == OpportunityStage.ClosedWon && o.ClosedAt >= e.EnrolledAt, ct);
    }

    private async Task<bool> ConditionAsync(JourneyEnrollment e, JourneyStep s, JourneyRecipient r, LoyaltySettings loyalty, CancellationToken ct)
    {
        switch (s.Condition)
        {
            case JourneyCondition.OpenedLastEmail:
                return e.LastEmailId.HasValue && await _db.EmailMessages.AnyAsync(m => m.Id == e.LastEmailId && m.OpenedAt != null, ct);
            case JourneyCondition.ClickedLastEmail:
                return e.LastEmailId.HasValue && await _db.EmailMessages.AnyAsync(m => m.Id == e.LastEmailId && m.ClickedAt != null, ct);
            case JourneyCondition.HasActivity:
                return await _db.Activities.IgnoreQueryFilters().AnyAsync(a => a.Status == ActivityStatus.Completed && a.CompletedAt >= e.EnrolledAt
                    && ((r.LeadId != null && a.LeadId == r.LeadId) || (r.ContactId != null && a.ContactId == r.ContactId) || (r.LeadId == null && r.CustomerId != null && a.CustomerId == r.CustomerId)), ct);
            case JourneyCondition.HasOpenOpportunity:
                return r.CustomerId.HasValue && await _db.Opportunities.IgnoreQueryFilters().AnyAsync(o => o.CustomerId == r.CustomerId && o.Stage != OpportunityStage.ClosedWon && o.Stage != OpportunityStage.ClosedLost, ct);
            case JourneyCondition.IsCustomer:
                return r.CustomerId.HasValue && await _db.Contracts.IgnoreQueryFilters().AnyAsync(c => c.CustomerId == r.CustomerId && (c.Status == ContractStatus.Active || c.Status == ContractStatus.Completed), ct);
            case JourneyCondition.LoyaltyTierAtLeast:
            {
                if (!r.CustomerId.HasValue) return false;
                var tierId = await _db.Customers.IgnoreQueryFilters().Where(c => c.Id == r.CustomerId).Select(c => c.LoyaltyTierId).FirstOrDefaultAsync(ct);
                var cur = loyalty.TierById(tierId); var need = loyalty.TierById(s.ConditionValue);
                return cur != null && need != null && cur.MinPoints >= need.MinPoints;
            }
        }
        return false;
    }

    public Dictionary<string, string?> Vars(JourneyRecipient r, string? unsub, LoyaltySettings loyalty, Customer? cust = null)
    {
        var v = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["Ten"] = r.Name, ["NguoiLienHe"] = r.Name, ["KhachHang"] = r.CustomerName ?? r.Name, ["Ngay"] = DateTime.Today.ToDate(), ["LinkHuyDangKy"] = unsub
        };
        if (cust != null)
        {
            v["DiemThuong"] = cust.LoyaltyPoints.ToString("N0");
            v["HangThanhVien"] = loyalty.TierById(cust.LoyaltyTierId)?.Label;
            if (cust.BirthDate is DateTime b)
            {
                // Tuổi tròn vào sinh nhật sắp tới (hoặc hôm nay)
                v["NgaySinh"] = b.ToString("dd/MM");
                v["Tuoi"] = CustomerUi.Age(b, DateTime.Today.AddDays(CustomerUi.DaysToBirthday(b) ?? 0))?.ToString();
            }
        }
        return v;
    }

    /// <summary>Soạn và xếp hàng email của bước (có theo dõi mở / bấm và liên kết từ chối nhận tin)</summary>
    private async Task<EmailMessage> SendEmailAsync(JourneyEnrollment e, JourneyStep step, JourneyRecipient r, SmtpSettings smtp, LoyaltySettings loyalty, CancellationToken ct)
    {
        var owner = r.OwnerId.HasValue ? await _db.Users.AsNoTracking().Where(u => u.Id == r.OwnerId).Select(u => new { u.FullName, u.Email }).FirstOrDefaultAsync(ct) : null;
        var cust = r.CustomerId.HasValue ? await _db.Customers.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(c => c.Id == r.CustomerId, ct) : null;
        var unsub = EmailService.Absolute(smtp, "/t/u?k=" + Uri.EscapeDataString(Token("u|" + e.Id)));
        var vars = Vars(r, unsub, loyalty, cust);
        vars["NhanVien"] = owner?.FullName; vars["EmailNhanVien"] = owner?.Email;
        if (r.CustomerId.HasValue)
        {
            var v = await _db.Vouchers.AsNoTracking().Include(x => x.Promotion).Where(x => x.CustomerId == r.CustomerId && x.SourceJourneyId == e.JourneyId && !x.IsRevoked)
                .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
            if (v != null) { vars["MaVoucher"] = v.Code; vars["GiaTriVoucher"] = VoucherService.Describe(v.Promotion!); vars["HanVoucher"] = v.ExpiresAt?.ToString("dd/MM/yyyy"); }
        }
        var subject = EmailService.Merge(step.Subject ?? "", vars);
        var msg = _mail.Queue(r.Email!, subject, "", "Journey", e.JourneyId, r.CustomerId, null);
        // Cần Id để gắn mã theo dõi: lưu trong giao dịch để tác vụ gửi email không đọc được thư khi nội dung còn trống
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.SaveChangesAsync(ct);
        msg.Body = BuildBody(step.Body ?? "", vars, msg.Id, unsub, smtp);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return msg;
    }

    public string BuildBody(string body, Dictionary<string, string?> vars, int messageId, string unsub, SmtpSettings smtp)
    {
        var html = EmailService.ToHtml(EmailService.Merge(body, vars));
        // Bấm liên kết: chuyển qua /t/c (ghi nhận rồi chuyển tiếp) – trừ liên kết từ chối nhận tin
        html = Regex.Replace(html, "href=\"(https?://[^\"]+)\"", m =>
        {
            var url = System.Net.WebUtility.HtmlDecode(m.Groups[1].Value);
            if (url == unsub) return m.Value;
            return "href=\"" + EmailService.Absolute(smtp, "/t/c?k=" + Uri.EscapeDataString(Token("c|" + messageId + "|" + url))) + "\"";
        }, RegexOptions.IgnoreCase);
        html += $"<p style=\"color:#9ca3af;font-size:11px;margin-top:24px\">{I18n.T("Không muốn nhận thêm email từ chúng tôi?")} <a href=\"{unsub}\" style=\"color:#9ca3af\">{I18n.T("Từ chối nhận tin")}</a></p>";
        html += $"<img src=\"{EmailService.Absolute(smtp, "/t/o?k=" + Uri.EscapeDataString(Token("o|" + messageId)))}\" width=\"1\" height=\"1\" alt=\"\" style=\"display:block;border:0\" />";
        return html;
    }

    /// <summary>Người nhận từ chối: ghi rút đồng ý email tiếp thị + thoát mọi hành trình đang chạy của đối tượng</summary>
    public async Task<bool> UnsubscribeAsync(int enrollmentId, string? ip)
    {
        var e = await _db.JourneyEnrollments.FirstOrDefaultAsync(x => x.Id == enrollmentId);
        if (e == null) return false;
        var r = await RecipientAsync(e.SubjectType, e.SubjectId);
        _consent.Record(e.SubjectType, e.SubjectId, r?.Email, ConsentPurpose.EmailMarketing, false, ConsentSource.Unsubscribe, I18n.T("Bấm \"Từ chối nhận tin\" trong email hành trình #{0}", e.JourneyId), null, ip);
        foreach (var x in await _db.JourneyEnrollments.Where(x => x.SubjectType == e.SubjectType && x.SubjectId == e.SubjectId && x.Status == EnrollmentStatus.Active).ToListAsync())
            Finish(x, EnrollmentStatus.Exited, I18n.T("Từ chối nhận tin"));
        await _db.SaveChangesAsync();
        return true;
    }

    private static string? Cut(string? s, int max) => s == null ? null : s.Length > max ? s[..(max - 1)] + "…" : s;
}

/// <summary>Tác vụ nền: mỗi 5 phút đưa đối tượng mới vào hành trình và chạy các bước đến hạn</summary>
public class JourneyWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<JourneyWorker> _log;
    public JourneyWorker(IServiceScopeFactory scopes, ILogger<JourneyWorker> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromSeconds(40), ct);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var svc = scope.ServiceProvider.GetRequiredService<JourneyService>();
                var enrolled = await svc.EnrollAsync(ct);
                var steps = await svc.ProcessAsync(ct);
                if (enrolled + steps > 0) _log.LogInformation("Hành trình: {Enrolled} đối tượng mới, {Steps} bước đã chạy", enrolled, steps);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested) { _log.LogWarning(ex, "Lỗi chạy hành trình khách hàng"); }
            try { await Task.Delay(TimeSpan.FromMinutes(5), ct); } catch (OperationCanceledException) { break; }
        }
    }
}

using System.Text.Json;
using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

/// <summary>Hành trình khách hàng tự động nhiều bước (email → chờ → điều kiện → giao việc...). Quản lý / quản trị.</summary>
[Authorize(Roles = AppRoles.ManagerGroup)]
public class JourneysController : CrmControllerBase
{
    private readonly JourneyService _svc;
    private readonly SettingsStore _settings;
    public JourneysController(CrmDbContext db, JourneyService svc, SettingsStore settings) : base(db) { _svc = svc; _settings = settings; }

    public record StepStat(int Reached, int Emails, int Opened, int Clicked);

    public async Task<IActionResult> Index()
    {
        var journeys = await Db.Journeys.AsNoTracking().Include(j => j.Steps).OrderBy(j => j.Status == JourneyStatus.Active ? 0 : j.Status == JourneyStatus.Paused ? 1 : 2).ThenByDescending(j => j.Id).ToListAsync();
        ViewBag.Enroll = (await Db.JourneyEnrollments.GroupBy(e => new { e.JourneyId, e.Status }).Select(g => new { g.Key.JourneyId, g.Key.Status, N = g.Count() }).ToListAsync())
            .GroupBy(x => x.JourneyId).ToDictionary(g => g.Key, g => g.ToDictionary(x => x.Status, x => x.N));
        ViewBag.Mail = (await Db.EmailMessages.Where(m => m.RelatedType == "Journey").GroupBy(m => m.RelatedId)
            .Select(g => new { g.Key, Sent = g.Count(), Opened = g.Count(m => m.OpenedAt != null), Clicked = g.Count(m => m.ClickedAt != null) }).ToListAsync())
            .Where(x => x.Key.HasValue).ToDictionary(x => x.Key!.Value, x => (x.Sent, x.Opened, x.Clicked));
        ViewBag.SiteReady = !string.IsNullOrWhiteSpace((await _settings.GetAsync<SmtpSettings>(SmtpSettings.Key)).SiteUrl);
        return View(journeys);
    }

    public async Task<IActionResult> Create(string? template, RfmSegment? rfm)
    {
        var j = new Journey { Status = JourneyStatus.Draft };
        var steps = new List<JourneyStep>();
        // Mẫu dựng sẵn
        switch (template)
        {
            case "welcome":
                j.Name = I18n.T("Chào mừng khách hàng mới"); j.Entry = JourneyEntry.NewCustomer;
                steps.Add(new() { Type = JourneyStepType.SendEmail, Subject = ("Chào mừng {{KhachHang}} đến với chúng tôi"), Body = ("Kính gửi {{Ten}},\n\nCảm ơn Quý khách đã tin tưởng hợp tác. {{NhanVien}} sẽ đồng hành cùng Quý khách trong quá trình triển khai.\n\nTrân trọng.") });
                steps.Add(new() { Type = JourneyStepType.Wait, WaitDays = 7 });
                steps.Add(new() { Type = JourneyStepType.CreateTask, TaskTitle = ("Gọi hỏi thăm sau 1 tuần sử dụng: {{KhachHang}}"), TaskDueDays = 1 });
                steps.Add(new() { Type = JourneyStepType.Wait, WaitDays = 23 });
                steps.Add(new() { Type = JourneyStepType.SendEmail, Subject = ("{{KhachHang}} – một tháng đồng hành"), Body = ("Kính gửi {{Ten}},\n\nSau một tháng sử dụng, Quý khách có cần hỗ trợ gì thêm không? Vui lòng phản hồi email này hoặc liên hệ {{NhanVien}}.\n\nTrân trọng.") });
                break;
            case "nurture":
                j.Name = I18n.T("Nuôi dưỡng lead mới"); j.Entry = JourneyEntry.LeadCreated;
                steps.Add(new() { Type = JourneyStepType.SendEmail, Subject = ("Cảm ơn {{Ten}} đã quan tâm"), Body = ("Chào {{Ten}},\n\nCảm ơn anh/chị đã quan tâm. Tài liệu giới thiệu: https://example.com/brochure\n\nTrân trọng.") });
                steps.Add(new() { Type = JourneyStepType.Wait, WaitDays = 3 });
                steps.Add(new() { Type = JourneyStepType.Condition, Condition = JourneyCondition.OpenedLastEmail, ElseGoto = 6 });
                steps.Add(new() { Type = JourneyStepType.CreateTask, TaskTitle = ("Gọi lead đã mở email: {{Ten}}"), TaskDueDays = 0 });
                steps.Add(new() { Type = JourneyStepType.Notify, TaskTitle = ("{{Ten}} đã mở email giới thiệu – nên gọi ngay") });
                steps.Add(new() { Type = JourneyStepType.SendEmail, Subject = ("{{Ten}} – mời trao đổi 15 phút"), Body = ("Chào {{Ten}},\n\nAnh/chị có thể dành 15 phút để chúng tôi tư vấn giải pháp phù hợp không?\n\nTrân trọng,\n{{NhanVien}}") });
                break;
            case "renewal":
                j.Name = I18n.T("Nhắc gia hạn hợp đồng"); j.Entry = JourneyEntry.ContractExpiring; j.EntryDays = 45; j.AllowReentry = true; j.ReentryDays = 300;
                steps.Add(new() { Type = JourneyStepType.SendEmail, Subject = ("{{KhachHang}} – hợp đồng sắp đến hạn gia hạn"), Body = ("Kính gửi {{Ten}},\n\nHợp đồng của Quý khách sắp hết hạn. {{NhanVien}} sẽ liên hệ để trao đổi phương án gia hạn với ưu đãi dành cho khách hàng thân thiết.\n\nTrân trọng.") });
                steps.Add(new() { Type = JourneyStepType.CreateTask, TaskTitle = ("Liên hệ gia hạn hợp đồng: {{KhachHang}}"), TaskDueDays = 2 });
                steps.Add(new() { Type = JourneyStepType.Wait, WaitDays = 14 });
                steps.Add(new() { Type = JourneyStepType.Condition, Condition = JourneyCondition.HasOpenOpportunity, ElseGoto = 6 });
                steps.Add(new() { Type = JourneyStepType.Notify, TaskTitle = ("{{KhachHang}} đã có cơ hội gia hạn – theo dõi tiếp") });
                steps.Add(new() { Type = JourneyStepType.Notify, TaskTitle = ("{{KhachHang}} chưa có cơ hội gia hạn sau 2 tuần – cần xử lý") });
                break;
            case "birthday":
                j.Name = I18n.T("Chúc mừng sinh nhật khách hàng"); j.Entry = JourneyEntry.CustomerBirthday; j.EntryDays = 0; j.ExitOnConversion = false;
                j.Description = I18n.T("Khách hàng cá nhân: tặng điểm thưởng, gửi email chúc mừng đúng ngày sinh nhật và giao việc gọi điện chúc mừng.");
                steps.Add(new() { Type = JourneyStepType.AddPoints, ConditionValue = 200 });
                steps.Add(new() { Type = JourneyStepType.SendEmail, Subject = ("Chúc mừng sinh nhật {{Ten}}!"), Body = ("Chào {{Ten}},\n\nNhân dịp sinh nhật lần thứ {{Tuoi}}, chúng tôi xin gửi lời chúc sức khoẻ, hạnh phúc và thành công.\n\nQuà tặng: 200 điểm thưởng đã được cộng vào tài khoản. Hiện Quý khách có {{DiemThuong}} điểm (hạng {{HangThanhVien}}) để dùng cho lần mua tiếp theo.\n\nTrân trọng,\n{{NhanVien}}") });
                steps.Add(new() { Type = JourneyStepType.CreateTask, TaskTitle = ("Gọi chúc mừng sinh nhật {{Ten}}"), TaskDueDays = 0 });
                break;
            case "rfm" when rfm.HasValue:
            {
                // Hành trình cho một nhóm RFM: đối tượng là người liên hệ chính của khách hàng thuộc nhóm
                var r = rfm.Value;
                j.Name = I18n.T("Chăm sóc nhóm {0}", r.GetDisplayName()); j.Entry = JourneyEntry.Segment; j.AllowReentry = true; j.ReentryDays = 90;
                j.Description = RfmService.Advice(r);
                j.SegmentJson = System.Text.Json.JsonSerializer.Serialize(new JourneySegment { Subject = nameof(Customer), RfmSegment = r });
                var (subject, body, task) = r switch
                {
                    RfmSegment.Champions or RfmSegment.Loyal => ("Cảm ơn {{Ten}} đã luôn đồng hành", "Kính gửi {{Ten}},\n\nCảm ơn Quý khách đã tin dùng sản phẩm của chúng tôi. Quý khách đang có {{DiemThuong}} điểm thưởng (hạng {{HangThanhVien}}). Chúng tôi có ưu đãi riêng dành cho khách hàng thân thiết – {{NhanVien}} sẽ liên hệ để giới thiệu.\n\nTrân trọng.", "Gọi tri ân, giới thiệu ưu đãi khách thân thiết: {{KhachHang}}"),
                    RfmSegment.AtRisk or RfmSegment.CantLose => ("{{KhachHang}} – chúng tôi nhớ Quý khách", "Kính gửi {{Ten}},\n\nĐã lâu chúng tôi chưa có dịp phục vụ Quý khách. Quý khách có cần hỗ trợ gì không? Ưu đãi dành riêng cho lần mua tiếp theo đang chờ Quý khách.\n\nTrân trọng,\n{{NhanVien}}", "Gọi hỏi thăm khách lâu không mua, tìm hiểu lý do: {{KhachHang}}"),
                    RfmSegment.New => ("Chào mừng {{Ten}}", "Kính gửi {{Ten}},\n\nCảm ơn Quý khách đã mua hàng lần đầu. {{NhanVien}} luôn sẵn sàng hỗ trợ Quý khách trong quá trình sử dụng.\n\nTrân trọng.", "Gọi chăm sóc sau lần mua đầu: {{KhachHang}}"),
                    _ => ("{{KhachHang}} – ưu đãi dành cho Quý khách", "Kính gửi {{Ten}},\n\nChúng tôi gửi tới Quý khách ưu đãi có thời hạn cho lần mua tiếp theo. Vui lòng phản hồi email này hoặc liên hệ {{NhanVien}}.\n\nTrân trọng.", "Liên hệ chăm sóc: {{KhachHang}}")
                };
                steps.Add(new() { Type = JourneyStepType.SendEmail, Subject = subject, Body = body });
                steps.Add(new() { Type = JourneyStepType.Wait, WaitDays = 3 });
                steps.Add(new() { Type = JourneyStepType.CreateTask, TaskTitle = task, TaskDueDays = 1 });
                break;
            }
            case "winback":
                j.Name = I18n.T("Kéo khách quay lại mua"); j.Entry = JourneyEntry.NoPurchase; j.EntryDays = 180; j.AllowReentry = true; j.ReentryDays = 180;
                steps.Add(new() { Type = JourneyStepType.SendEmail, Subject = ("{{KhachHang}} – ưu đãi dành riêng cho Quý khách"), Body = ("Kính gửi {{Ten}},\n\nĐã lâu chúng tôi chưa có dịp phục vụ Quý khách. Quý khách đang có {{DiemThuong}} điểm thưởng (hạng {{HangThanhVien}}) có thể dùng cho đơn hàng tiếp theo.\n\nTrân trọng.") });
                steps.Add(new() { Type = JourneyStepType.Wait, WaitDays = 5 });
                steps.Add(new() { Type = JourneyStepType.CreateTask, TaskTitle = ("Gọi chăm sóc khách lâu không mua: {{KhachHang}}"), TaskDueDays = 1 });
                break;
        }
        for (var i = 0; i < steps.Count; i++) steps[i].Position = i + 1;
        j.Steps = steps;
        await LoadAsync();
        return View("Edit", j);
    }

    public async Task<IActionResult> Edit(int id)
    {
        var j = await Db.Journeys.AsNoTracking().Include(x => x.Steps).FirstOrDefaultAsync(x => x.Id == id);
        if (j == null) return NotFound();
        j.Steps = j.Steps.OrderBy(s => s.Position).ToList();
        await LoadAsync();
        return View(j);
    }

    public class StepInput
    {
        public int Id { get; set; }
        public JourneyStepType Type { get; set; }
        public string? Subject { get; set; }
        public string? Body { get; set; }
        public int WaitDays { get; set; }
        public int WaitHours { get; set; }
        public JourneyCondition? Condition { get; set; }
        public int? ConditionValue { get; set; }
        public int? ElseGoto { get; set; }
        public string? TaskTitle { get; set; }
        public int TaskDueDays { get; set; }
        public int? TagId { get; set; }
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(Journey model, [Bind(Prefix = "Seg")] JourneySegment seg, string? stepsJson)
    {
        List<StepInput> steps;
        try { steps = JsonSerializer.Deserialize<List<StepInput>>(stepsJson ?? "[]", new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? new(); }
        catch { steps = new(); ModelState.AddModelError("", I18n.T("Danh sách bước không hợp lệ.")); }
        for (var i = 0; i < steps.Count; i++)
        {
            var s = steps[i]; var n = i + 1;
            if (s.Type == JourneyStepType.SendEmail && (string.IsNullOrWhiteSpace(s.Subject) || string.IsNullOrWhiteSpace(s.Body)))
                ModelState.AddModelError("", I18n.T("Bước {0}: email cần tiêu đề và nội dung.", n));
            if (s.Type == JourneyStepType.Wait && s.WaitDays <= 0 && s.WaitHours <= 0) ModelState.AddModelError("", I18n.T("Bước {0}: thời gian chờ phải lớn hơn 0.", n));
            if (s.Type == JourneyStepType.Condition && s.Condition == null) ModelState.AddModelError("", I18n.T("Bước {0}: chọn điều kiện.", n));
            if (s.Type == JourneyStepType.Condition && s.ElseGoto is > 0 && (s.ElseGoto > steps.Count || s.ElseGoto == n)) ModelState.AddModelError("", I18n.T("Bước {0}: bước nhảy tới không hợp lệ.", n));
            if (s.Type == JourneyStepType.AddTag && s.TagId == null) ModelState.AddModelError("", I18n.T("Bước {0}: chọn nhãn.", n));
            if (s.Type == JourneyStepType.AddPoints && s.ConditionValue is not (> 0 and <= 100_000)) ModelState.AddModelError("", I18n.T("Bước {0}: số điểm tặng từ 1 đến 100.000.", n));
            if (s.Type == JourneyStepType.AddVoucher && (s.ConditionValue == null || !await Db.Promotions.AnyAsync(p => p.Id == s.ConditionValue))) ModelState.AddModelError("", I18n.T("Bước {0}: chọn chương trình khuyến mãi.", n));
            if (s.Type is JourneyStepType.CreateTask && string.IsNullOrWhiteSpace(s.TaskTitle)) ModelState.AddModelError("", I18n.T("Bước {0}: nhập nội dung công việc.", n));
        }
        if (steps.Count > 30) ModelState.AddModelError("", I18n.T("Tối đa 30 bước."));
        ModelState.Remove(nameof(model.Steps));
        if (!ModelState.IsValid)
        {
            model.SegmentJson = JsonSerializer.Serialize(seg);
            model.Steps = steps.Select((s, i) => ToStep(s, i + 1, model.Id)).ToList();
            await LoadAsync();
            return View("Edit", model);
        }
        Journey j;
        if (model.Id == 0)
        {
            j = new Journey { Status = JourneyStatus.Draft, CreatedById = CurrentUserId, CreatedAt = DateTime.Now };
            Db.Journeys.Add(j);
        }
        else j = await Db.Journeys.Include(x => x.Steps).FirstOrDefaultAsync(x => x.Id == model.Id) ?? throw new InvalidOperationException();
        j.Name = model.Name.Trim(); j.Description = model.Description; j.Entry = model.Entry; j.EntryDays = model.Entry == JourneyEntry.CustomerBirthday ? Math.Clamp(model.EntryDays, 0, 30) : Math.Clamp(model.EntryDays, 1, 3650);
        j.AllowReentry = model.AllowReentry; j.ReentryDays = Math.Clamp(model.ReentryDays, 1, 3650); j.ExitOnConversion = model.ExitOnConversion;
        j.SegmentJson = model.Entry == JourneyEntry.Segment ? JsonSerializer.Serialize(seg) : null;
        j.UpdatedAt = DateTime.Now;
        // Cập nhật bước: giữ Id bước cũ (thống kê theo bước), thêm mới, xóa bước bị bỏ
        var keep = new HashSet<int>();
        for (var i = 0; i < steps.Count; i++)
        {
            var input = steps[i];
            var existing = input.Id > 0 ? j.Steps.FirstOrDefault(s => s.Id == input.Id) : null;
            var target = existing ?? new JourneyStep();
            var fresh = ToStep(input, i + 1, j.Id);
            target.Position = fresh.Position; target.Type = fresh.Type; target.Subject = fresh.Subject; target.Body = fresh.Body; target.WaitDays = fresh.WaitDays; target.WaitHours = fresh.WaitHours;
            target.Condition = fresh.Condition; target.ConditionValue = fresh.ConditionValue; target.ElseGoto = fresh.ElseGoto; target.TaskTitle = fresh.TaskTitle; target.TaskDueDays = fresh.TaskDueDays; target.TagId = fresh.TagId;
            if (existing == null) j.Steps.Add(target); else keep.Add(existing.Id);
        }
        foreach (var old in j.Steps.Where(s => s.Id > 0 && !keep.Contains(s.Id)).ToList()) { j.Steps.Remove(old); Db.JourneySteps.Remove(old); }
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã lưu hành trình \"{0}\".", j.Name);
        return RedirectToAction(nameof(Details), new { id = j.Id });
    }

    private static JourneyStep ToStep(StepInput s, int pos, int journeyId) => new()
    {
        Id = s.Id, JourneyId = journeyId, Position = pos, Type = s.Type, Subject = s.Type == JourneyStepType.SendEmail ? Cut(s.Subject, 300) : null,
        Body = s.Type == JourneyStepType.SendEmail ? s.Body : null, WaitDays = s.Type == JourneyStepType.Wait ? Math.Clamp(s.WaitDays, 0, 365) : 0,
        WaitHours = s.Type == JourneyStepType.Wait ? Math.Clamp(s.WaitHours, 0, 23) : 0, Condition = s.Type == JourneyStepType.Condition ? s.Condition : null,
        ConditionValue = s.Type is JourneyStepType.Condition or JourneyStepType.AddPoints or JourneyStepType.AddVoucher ? s.ConditionValue : null, ElseGoto = s.Type == JourneyStepType.Condition ? s.ElseGoto : null,
        TaskTitle = s.Type is JourneyStepType.CreateTask or JourneyStepType.Notify ? Cut(s.TaskTitle, 200) : null, TaskDueDays = Math.Clamp(s.TaskDueDays, 0, 60),
        TagId = s.Type == JourneyStepType.AddTag ? s.TagId : null
    };

    private static string? Cut(string? s, int max) => s == null ? null : s.Length > max ? s[..max] : s;

    public async Task<IActionResult> Details(int id)
    {
        var j = await Db.Journeys.AsNoTracking().Include(x => x.Steps).FirstOrDefaultAsync(x => x.Id == id);
        if (j == null) return NotFound();
        j.Steps = j.Steps.OrderBy(s => s.Position).ToList();
        var logs = await Db.JourneyLogs.AsNoTracking().Where(l => l.JourneyId == id && l.StepId != null)
            .GroupBy(l => l.StepId!.Value).Select(g => new { g.Key, Reached = g.Select(l => l.EnrollmentId).Distinct().Count() }).ToListAsync();
        var mails = await (from l in Db.JourneyLogs.Where(l => l.JourneyId == id && l.EmailMessageId != null)
                           join m in Db.EmailMessages on l.EmailMessageId equals m.Id
                           group m by l.StepId into g
                           select new { StepId = g.Key, Sent = g.Count(), Opened = g.Count(m => m.OpenedAt != null), Clicked = g.Count(m => m.ClickedAt != null) }).ToListAsync();
        ViewBag.Stats = j.Steps.ToDictionary(s => s.Id, s =>
        {
            var m = mails.FirstOrDefault(x => x.StepId == s.Id);
            return new StepStat(logs.FirstOrDefault(x => x.Key == s.Id)?.Reached ?? 0, m?.Sent ?? 0, m?.Opened ?? 0, m?.Clicked ?? 0);
        });
        ViewBag.Counts = await Db.JourneyEnrollments.Where(e => e.JourneyId == id).GroupBy(e => e.Status).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        var recent = await Db.JourneyEnrollments.AsNoTracking().Where(e => e.JourneyId == id).OrderByDescending(e => e.Id).Take(100).ToListAsync();
        var names = new Dictionary<string, string>();
        foreach (var g in recent.GroupBy(e => e.SubjectType))
        {
            var ids = g.Select(e => e.SubjectId).Distinct().ToList();
            var dict = g.Key switch
            {
                nameof(Lead) => await Db.Leads.IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.FullName),
                nameof(Contact) => await Db.Contacts.IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.FullName),
                _ => await Db.Customers.IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name)
            };
            foreach (var (k, v) in dict) names[g.Key + ":" + k] = v;
        }
        ViewBag.Recent = recent;
        ViewBag.Names = names;
        ViewBag.Audience = j.Status == JourneyStatus.Draft || j.Entry == JourneyEntry.Segment ? (await _svc.CandidatesAsync(new Journey { Entry = j.Entry, EntryDays = j.EntryDays, SegmentJson = j.SegmentJson, ActivatedAt = j.ActivatedAt ?? DateTime.Now.AddDays(-30) })).Count : (int?)null;
        ViewBag.Tags = await Db.Tags.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Name);
        ViewBag.Promotions = await Db.Promotions.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Name);
        ViewBag.Loyalty = await _settings.GetAsync<LoyaltySettings>(LoyaltySettings.Key);
        return View(j);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Activate(int id)
    {
        var j = await Db.Journeys.Include(x => x.Steps).FirstOrDefaultAsync(x => x.Id == id);
        if (j == null) return NotFound();
        if (j.Steps.Count == 0) { TempData["Error"] = I18n.T("Hành trình chưa có bước nào."); return RedirectToAction(nameof(Details), new { id }); }
        j.Status = JourneyStatus.Active;
        j.ActivatedAt ??= DateTime.Now;
        await Db.SaveChangesAsync();
        var n = await _svc.EnrollAsync(j);
        await _svc.ProcessAsync();
        TempData["Success"] = I18n.T("Hành trình \"{0}\" đang chạy. Đã đưa {1} đối tượng vào hành trình.", j.Name, n);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Pause(int id)
    {
        var j = await Db.Journeys.FindAsync(id);
        if (j == null) return NotFound();
        j.Status = JourneyStatus.Paused;
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã tạm dừng hành trình \"{0}\". Đối tượng đang ở bước nào sẽ tiếp tục từ bước đó khi chạy lại.", j.Name);
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Gửi thử email của một bước tới email của người đang thao tác</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> TestStep(int id, int stepId)
    {
        var step = await Db.JourneySteps.AsNoTracking().FirstOrDefaultAsync(s => s.Id == stepId && s.JourneyId == id && s.Type == JourneyStepType.SendEmail);
        var me = await Db.Users.AsNoTracking().FirstAsync(u => u.Id == CurrentUserId);
        if (step == null || string.IsNullOrWhiteSpace(me.Email)) { TempData["Error"] = I18n.T("Không gửi thử được: tài khoản của bạn chưa có email."); return RedirectToAction(nameof(Details), new { id }); }
        var mail = HttpContext.RequestServices.GetRequiredService<EmailService>();
        var smtp = await mail.SettingsAsync();
        var r = new JourneyRecipient(nameof(Contact), 0, me.FullName, me.Email, me.Id, null, I18n.T("Công ty mẫu"), null, null);
        var vars = _svc.Vars(r, "#", await _settings.GetAsync<LoyaltySettings>(LoyaltySettings.Key));
        vars["NhanVien"] = me.FullName; vars["EmailNhanVien"] = me.Email; vars["DiemThuong"] = "120"; vars["HangThanhVien"] = I18n.T("Vàng"); vars["MaVoucher"] = "VC-AB12CD34"; vars["GiaTriVoucher"] = "10%"; vars["HanVoucher"] = DateTime.Today.AddDays(30).ToString("dd/MM/yyyy");
        mail.Queue(me.Email!, "[TEST] " + EmailService.Merge(step.Subject ?? "", vars), EmailService.ToHtml(EmailService.Merge(step.Body ?? "", vars)), "JourneyTest", id, null, CurrentUserId);
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã gửi thử tới {0}.", me.Email);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var j = await Db.Journeys.Include(x => x.Steps).FirstOrDefaultAsync(x => x.Id == id);
        if (j == null) return NotFound();
        if (j.Status == JourneyStatus.Active) { TempData["Error"] = I18n.T("Tạm dừng hành trình trước khi xóa."); return RedirectToAction(nameof(Details), new { id }); }
        await Db.JourneyLogs.Where(l => l.JourneyId == id).ExecuteDeleteAsync();
        await Db.JourneyEnrollments.Where(e => e.JourneyId == id).ExecuteDeleteAsync();
        Db.JourneySteps.RemoveRange(j.Steps);
        Db.Journeys.Remove(j);
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã xóa hành trình \"{0}\".", j.Name);
        return RedirectToAction(nameof(Index));
    }

    private async Task LoadAsync()
    {
        ViewBag.Tags = await Db.Tags.AsNoTracking().OrderBy(t => t.Name).Select(t => new { t.Id, t.Name }).ToListAsync();
        ViewBag.Promotions = await Db.Promotions.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.Name).Select(p => new { p.Id, p.Name }).ToListAsync();
        ViewBag.Templates = await Db.EmailTemplates.AsNoTracking().Where(t => t.IsActive && t.Code == null).OrderBy(t => t.Name).Select(t => new { t.Id, t.Name, t.Subject, t.Body }).ToListAsync();
        ViewBag.Loyalty = await _settings.GetAsync<LoyaltySettings>(LoyaltySettings.Key);
        ViewBag.Industries = await Db.Customers.Where(c => c.Industry != null).Select(c => c.Industry!).Distinct().OrderBy(x => x).ToListAsync();
        ViewBag.Cities = await Db.Customers.Where(c => c.City != null).Select(c => c.City!).Distinct().OrderBy(x => x).ToListAsync();
        await LoadOwnersAsync(null);
    }
}

/// <summary>Theo dõi email (mở / bấm liên kết) và từ chối nhận tin – không cần đăng nhập</summary>
[AllowAnonymous]
[Route("t")]
public class TrackController : Controller
{
    private static readonly byte[] Pixel = Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7");
    private readonly CrmDbContext _db;
    private readonly JourneyService _svc;
    public TrackController(CrmDbContext db, JourneyService svc) { _db = db; _svc = svc; }

    [HttpGet("o")]
    public async Task<IActionResult> Open(string? k)
    {
        var p = _svc.ReadToken(k)?.Split('|');
        var stamp = DateTime.Now;
        if (p is { Length: 2 } && p[0] == "o" && int.TryParse(p[1], out var id))
            await _db.EmailMessages.Where(m => m.Id == id && m.OpenedAt == null).ExecuteUpdateAsync(s => s.SetProperty(m => m.OpenedAt, stamp));
        Response.Headers.CacheControl = "no-store";
        return File(Pixel, "image/gif");
    }

    [HttpGet("c")]
    public async Task<IActionResult> Click(string? k)
    {
        var raw = _svc.ReadToken(k);
        var p = raw?.Split('|', 3);
        if (p is { Length: 3 } && p[0] == "c" && int.TryParse(p[1], out var id) && Uri.TryCreate(p[2], UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps))
        {
            var now = DateTime.Now;
            await _db.EmailMessages.Where(m => m.Id == id).ExecuteUpdateAsync(s => s.SetProperty(m => m.ClickedAt, m => m.ClickedAt ?? now).SetProperty(m => m.OpenedAt, m => m.OpenedAt ?? now));
            return Redirect(url.ToString());
        }
        return NotFound();
    }

    [HttpGet("u")]
    public async Task<IActionResult> Unsubscribe(string? k)
    {
        var p = _svc.ReadToken(k)?.Split('|');
        var ok = p is { Length: 2 } && p[0] == "u" && int.TryParse(p[1], out var eid) && await _svc.UnsubscribeAsync(eid, HttpContext.Connection.RemoteIpAddress?.ToString());
        return View("~/Views/Emails/Unsubscribe.cshtml", ok);
    }
}

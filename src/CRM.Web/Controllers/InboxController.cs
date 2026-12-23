using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

public class InboxViewModel
{
    public string Box { get; set; } = "open";
    public ChannelType? Channel { get; set; }
    public string? Q { get; set; }
    public List<Conversation> Items { get; set; } = new();
    public Dictionary<string, int> Counts { get; set; } = new();
    public Conversation? Selected { get; set; }
    public List<ConversationMessage> Messages { get; set; } = new();
    /// <summary>Các kênh khác của cùng người liên hệ / khách hàng (định danh xuyên kênh)</summary>
    public List<ChannelIdentity> OtherIdentities { get; set; } = new();
    public string? LinkedName { get; set; }
    public string? LinkedUrl { get; set; }
    public DateTime Now { get; set; } = DateTime.Now;
}

/// <summary>Hộp thư hợp nhất: mọi cuộc trò chuyện với khách hàng trên mọi kênh ở một nơi</summary>
public class InboxController : CrmControllerBase
{
    private readonly InboxService _inbox;
    private readonly PermissionService _perms;
    public InboxController(CrmDbContext db, InboxService inbox, PermissionService perms) : base(db) { _inbox = inbox; _perms = perms; }

    public async Task<IActionResult> Index(string? box, ChannelType? channel, string? q, int? id)
    {
        var me = CurrentUserId;
        var vm = new InboxViewModel { Box = box is "mine" or "unassigned" or "open" or "closed" or "all" ? box : "open", Channel = channel, Q = q?.Trim() };
        var all = _inbox.Visible(User);
        var open = all.Where(c => c.Status != ConversationStatus.Closed);
        vm.Counts = new()
        {
            ["mine"] = await open.CountAsync(c => c.AssignedToId == me),
            ["unassigned"] = await open.CountAsync(c => c.AssignedToId == null),
            ["open"] = await open.CountAsync(),
            ["unread"] = await open.CountAsync(c => c.HasUnread)
        };
        var list = vm.Box switch
        {
            "mine" => open.Where(c => c.AssignedToId == me),
            "unassigned" => open.Where(c => c.AssignedToId == null),
            "closed" => all.Where(c => c.Status == ConversationStatus.Closed),
            "all" => all,
            _ => open
        };
        if (channel.HasValue) list = list.Where(c => c.Channel == channel);
        if (!string.IsNullOrEmpty(vm.Q))
        {
            var k = vm.Q;
            list = list.Where(c => c.Number.Contains(k) || (c.Subject != null && c.Subject.Contains(k)) || (c.Identity!.DisplayName != null && c.Identity.DisplayName.Contains(k))
                || (c.Identity.Email != null && c.Identity.Email.Contains(k)) || (c.Identity.Phone != null && c.Identity.Phone.Contains(k)) || (c.Customer != null && c.Customer.Name.Contains(k)));
        }
        vm.Items = await list.Include(c => c.Identity).Include(c => c.AssignedTo).Include(c => c.Customer).AsNoTracking()
            .OrderByDescending(c => c.HasUnread).ThenByDescending(c => c.LastMessageAt).Take(100).ToListAsync();

        if (id.HasValue)
        {
            var c = await all.Include(x => x.Identity).Include(x => x.AssignedTo).Include(x => x.Customer).Include(x => x.Contact).Include(x => x.Lead).Include(x => x.Ticket)
                .FirstOrDefaultAsync(x => x.Id == id);
            if (c == null) return NotAllowed();
            if (c.HasUnread && (c.AssignedToId == me || c.AssignedToId == null || User.IsSupportDesk())) { c.HasUnread = false; await Db.SaveChangesAsync(); }
            vm.Selected = c;
            vm.Messages = await Db.ConversationMessages.Include(m => m.Author).AsNoTracking().Where(m => m.ConversationId == c.Id).OrderBy(m => m.Id).ToListAsync();
            if (c.Contact != null) { vm.LinkedName = c.Contact.FullName + (c.Customer != null ? " – " + c.Customer.Name : ""); vm.LinkedUrl = c.CustomerId.HasValue ? $"/Customers/Details/{c.CustomerId}" : "/Contacts"; }
            else if (c.Customer != null) { vm.LinkedName = c.Customer.Name; vm.LinkedUrl = $"/Customers/Details/{c.CustomerId}"; }
            else if (c.Lead != null) { vm.LinkedName = c.Lead.FullName + " (lead)"; vm.LinkedUrl = $"/Leads/Details/{c.LeadId}"; }
            if (c.CustomerId != null || c.ContactId != null || c.LeadId != null)
                vm.OtherIdentities = await Db.ChannelIdentities.AsNoTracking().Where(i => i.Id != c.IdentityId
                    && ((c.ContactId != null && i.ContactId == c.ContactId) || (c.ContactId == null && c.CustomerId != null && i.CustomerId == c.CustomerId) || (c.LeadId != null && i.LeadId == c.LeadId)))
                    .OrderBy(i => i.Channel).ToListAsync();
            ViewBag.Users = new SelectList(await Db.UsersInScope.Where(u => u.IsActive).OrderBy(u => u.FullName).Select(u => new { u.Id, u.FullName }).ToListAsync(), "Id", "FullName", c.AssignedToId);
            ViewBag.CanEdit = _perms.Can(User, "Inbox." + PermissionService.Edit);
            ViewBag.CanLead = _perms.Can(User, "Leads." + PermissionService.Create);
            ViewBag.CanTicket = _perms.Can(User, "Tickets." + PermissionService.Create);
        }
        return View(vm);
    }

    /// <summary>Dấu thay đổi để trang tự tải lại khi có tin mới (gọi mỗi 10 giây)</summary>
    [HttpGet]
    public async Task<IActionResult> Poll(int? id)
    {
        var last = await _inbox.Visible(User).Where(c => c.Status != ConversationStatus.Closed).MaxAsync(c => (DateTime?)c.LastMessageAt);
        var msg = id.HasValue && await _inbox.Visible(User).AnyAsync(c => c.Id == id)
            ? await Db.ConversationMessages.Where(m => m.ConversationId == id).MaxAsync(m => (int?)m.Id) : null;
        return Json(new { stamp = $"{last?.Ticks}:{msg}" });
    }

    private async Task<Conversation?> LoadAsync(int id) => await _inbox.Visible(User).Include(c => c.Identity).FirstOrDefaultAsync(c => c.Id == id);

    private IActionResult Back(int id) => RedirectToAction(nameof(Index), new { id, box = Request.Form["box"].ToString() is { Length: > 0 } b ? b : null });

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Reply(int id, string? body, bool note)
    {
        var c = await LoadAsync(id);
        if (c == null) return NotAllowed();
        if (string.IsNullOrWhiteSpace(body)) { TempData["Error"] = I18n.T("Vui lòng nhập nội dung."); return Back(id); }
        await _inbox.ReplyAsync(c, CurrentUserId, body, note);
        if (!note && c.Channel is ChannelType.Zalo or ChannelType.Facebook or ChannelType.Sms)
            TempData["Error"] = I18n.T("Kênh {0} chưa được kết nối: tin trả lời đã lưu nhưng chưa gửi tới khách.", c.Channel.GetDisplayName());
        return Back(id);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Assign(int id, int? ownerId)
    {
        var c = await LoadAsync(id);
        if (c == null) return NotAllowed();
        if (ownerId.HasValue && !await Db.UsersInScope.AnyAsync(u => u.Id == ownerId && u.IsActive)) return BadRequest();
        if (c.AssignedToId != ownerId)
        {
            c.AssignedToId = ownerId;
            var name = ownerId.HasValue ? await Db.Users.Where(u => u.Id == ownerId).Select(u => u.FullName).FirstOrDefaultAsync() : null;
            Db.ConversationMessages.Add(new ConversationMessage { ConversationId = id, Direction = MessageDirection.System, AuthorId = CurrentUserId,
                Body = name != null ? I18n.T("Phân công cho {0}.", name) : I18n.T("Bỏ phân công."), CreatedAt = DateTime.Now });
            if (ownerId.HasValue && ownerId != CurrentUserId)
                HttpContext.RequestServices.GetRequiredService<NotificationService>().Add(ownerId, "inbox", I18n.T("Bạn được giao cuộc trò chuyện {0}", c.Number), $"/Inbox?id={id}", CurrentUserId);
            await Db.SaveChangesAsync();
        }
        return Back(id);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetStatus(int id, ConversationStatus status)
    {
        var c = await LoadAsync(id);
        if (c == null) return NotAllowed();
        if (!Enum.IsDefined(status) || status == ConversationStatus.New) return BadRequest();
        if (c.Status != status)
        {
            Db.ConversationMessages.Add(new ConversationMessage { ConversationId = id, Direction = MessageDirection.System, AuthorId = CurrentUserId,
                Body = I18n.T("Chuyển trạng thái: {0} → {1}.", c.Status.GetDisplayName(), status.GetDisplayName()), CreatedAt = DateTime.Now });
            c.Status = status;
            c.ClosedAt = status == ConversationStatus.Closed ? DateTime.Now : null;
            c.HasUnread = false;
            await Db.SaveChangesAsync();
        }
        return Back(id);
    }

    /// <summary>Tìm khách hàng / người liên hệ / lead để gắn với người gửi</summary>
    [HttpGet]
    public async Task<IActionResult> LinkSearch(string? q)
    {
        q = q?.Trim();
        if (string.IsNullOrEmpty(q) || q.Length < 2) return Json(Array.Empty<object>());
        var contacts = await Db.Contacts.VisibleTo(User, Db).Where(c => c.AnonymizedAt == null && (c.FullName.Contains(q) || (c.Email != null && c.Email.Contains(q)) || (c.Phone != null && c.Phone.Contains(q))))
            .OrderBy(c => c.FullName).Take(8).Select(c => new { kind = "contact", id = c.Id, name = c.FullName, sub = c.Customer != null ? c.Customer.Name : "" }).ToListAsync();
        var customers = await Db.Customers.VisibleTo(User, Db).Where(c => c.AnonymizedAt == null && (c.Name.Contains(q) || c.Code.Contains(q) || (c.Email != null && c.Email.Contains(q)) || (c.Phone != null && c.Phone.Contains(q))))
            .OrderBy(c => c.Name).Take(8).Select(c => new { kind = "customer", id = c.Id, name = c.Name, sub = c.Code }).ToListAsync();
        var leads = await Db.Leads.VisibleTo(User, Db).Where(l => l.AnonymizedAt == null && l.Status != LeadStatus.Converted && (l.FullName.Contains(q) || (l.Email != null && l.Email.Contains(q)) || (l.Phone != null && l.Phone.Contains(q))))
            .OrderBy(l => l.FullName).Take(8).Select(l => new { kind = "lead", id = l.Id, name = l.FullName, sub = l.Company ?? "" }).ToListAsync();
        return Json(contacts.Concat(customers).Concat(leads));
    }

    /// <summary>Gắn người gửi (danh tính trên kênh) với người liên hệ / khách hàng / lead – áp dụng cho mọi cuộc trò chuyện của danh tính</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Link(int id, string kind, int targetId)
    {
        var c = await LoadAsync(id);
        if (c == null) return NotAllowed();
        var identity = await Db.ChannelIdentities.FirstAsync(i => i.Id == c.IdentityId);
        string? name = null;
        switch (kind)
        {
            case "contact":
                var ct = await Db.Contacts.VisibleTo(User, Db).Where(x => x.Id == targetId).Select(x => new { x.Id, x.CustomerId, x.FullName }).FirstOrDefaultAsync();
                if (ct == null) return NotAllowed();
                await _inbox.LinkAsync(identity, ct.CustomerId, ct.Id, null); name = ct.FullName;
                break;
            case "customer":
                var cu = await Db.Customers.VisibleTo(User, Db).Where(x => x.Id == targetId).Select(x => new { x.Id, x.Name }).FirstOrDefaultAsync();
                if (cu == null) return NotAllowed();
                await _inbox.LinkAsync(identity, cu.Id, null, null); name = cu.Name;
                break;
            case "lead":
                var ld = await Db.Leads.VisibleTo(User, Db).Where(x => x.Id == targetId).Select(x => new { x.Id, x.FullName, x.ConvertedCustomerId }).FirstOrDefaultAsync();
                if (ld == null) return NotAllowed();
                await _inbox.LinkAsync(identity, ld.ConvertedCustomerId, null, ld.ConvertedCustomerId == null ? ld.Id : null); name = ld.FullName;
                break;
            default: return BadRequest();
        }
        Db.ConversationMessages.Add(new ConversationMessage { ConversationId = id, Direction = MessageDirection.System, AuthorId = CurrentUserId, Body = I18n.T("Gắn người gửi với {0}.", name), CreatedAt = DateTime.Now });
        await Db.SaveChangesAsync();
        return Back(id);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Unlink(int id)
    {
        var c = await LoadAsync(id);
        if (c == null) return NotAllowed();
        var identity = await Db.ChannelIdentities.FirstAsync(i => i.Id == c.IdentityId);
        await _inbox.LinkAsync(identity, null, null, null);
        Db.ConversationMessages.Add(new ConversationMessage { ConversationId = id, Direction = MessageDirection.System, AuthorId = CurrentUserId, Body = I18n.T("Bỏ gắn người gửi."), CreatedAt = DateTime.Now });
        await Db.SaveChangesAsync();
        return Back(id);
    }

    /// <summary>Tạo lead từ người gửi chưa có trong CRM và gắn vào cuộc trò chuyện</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateLead(int id)
    {
        if (!_perms.Can(User, "Leads." + PermissionService.Create)) return NotAllowed();
        var c = await LoadAsync(id);
        if (c == null) return NotAllowed();
        if (c.CustomerId != null || c.ContactId != null || c.LeadId != null) { TempData["Error"] = I18n.T("Người gửi đã được gắn với khách hàng / lead."); return Back(id); }
        var i = c.Identity!;
        var first = await Db.ConversationMessages.Where(m => m.ConversationId == id && m.Direction == MessageDirection.Inbound).OrderBy(m => m.Id).Select(m => m.Body).FirstOrDefaultAsync();
        var lead = new Lead
        {
            FullName = InboxService.Cut(i.DisplayName ?? i.Email ?? i.Phone ?? c.Number, 150)!, Email = i.Email, Phone = InboxService.Cut(i.Phone, 20),
            Source = c.Channel == ChannelType.Email ? LeadSource.EmailCampaign : c.Channel is ChannelType.Zalo or ChannelType.Facebook ? LeadSource.Social : LeadSource.Website,
            Status = LeadStatus.Contacted, OwnerId = CurrentUserId, CreatedAt = DateTime.Now,
            Description = InboxService.Cut(I18n.T("Từ cuộc trò chuyện {0} ({1}): {2}", c.Number, c.Channel.GetDisplayName(), first ?? ""), 2000)
        };
        Db.Leads.Add(lead);
        await Db.SaveChangesAsync();
        var identity = await Db.ChannelIdentities.FirstAsync(x => x.Id == c.IdentityId);
        await _inbox.LinkAsync(identity, null, null, lead.Id);
        Db.ConversationMessages.Add(new ConversationMessage { ConversationId = id, Direction = MessageDirection.System, AuthorId = CurrentUserId, Body = I18n.T("Tạo lead {0} từ cuộc trò chuyện.", lead.FullName), CreatedAt = DateTime.Now });
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã tạo lead {0}.", lead.FullName);
        return Back(id);
    }

    /// <summary>Tạo phiếu hỗ trợ từ cuộc trò chuyện (cần gắn khách hàng trước)</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateTicket(int id)
    {
        if (!_perms.Can(User, "Tickets." + PermissionService.Create)) return NotAllowed();
        var c = await LoadAsync(id);
        if (c == null) return NotAllowed();
        if (c.TicketId != null) return RedirectToAction("Details", "Tickets", new { id = c.TicketId });
        if (c.CustomerId == null) { TempData["Error"] = I18n.T("Gắn người gửi với khách hàng hoặc người liên hệ trước khi tạo phiếu hỗ trợ."); return Back(id); }
        var texts = await Db.ConversationMessages.Where(m => m.ConversationId == id && m.Direction == MessageDirection.Inbound).OrderBy(m => m.Id).Select(m => m.Body).Take(10).ToListAsync();
        var prefix = $"YC-{DateTime.Today:yyyy}-";
        var n = await Db.Tickets.IgnoreQueryFilters().CountAsync(x => x.Number.StartsWith(prefix)) + 1;
        string no;
        do no = $"{prefix}{n++:0000}"; while (await Db.Tickets.IgnoreQueryFilters().AnyAsync(x => x.Number == no));
        var t = new Ticket
        {
            Number = no, Subject = InboxService.Cut(c.Subject ?? texts.FirstOrDefault() ?? c.Number, 200)!, Description = InboxService.Cut(string.Join("\n\n", texts), 4000),
            CustomerId = c.CustomerId, ContactId = c.ContactId, ReporterEmail = c.ContactId == null ? c.Identity!.Email : null,
            Channel = c.Channel switch { ChannelType.Email => TicketChannel.Email, ChannelType.Zalo => TicketChannel.Zalo, ChannelType.Phone => TicketChannel.Phone, ChannelType.WebChat => TicketChannel.Web, _ => TicketChannel.Other },
            OwnerId = User.IsSupportDesk() ? CurrentUserId : null, CreatedById = CurrentUserId, CreatedAt = DateTime.Now
        };
        t.Status = t.OwnerId.HasValue ? TicketStatus.InProgress : TicketStatus.New;
        t.ApplySla();
        t.Comments.Add(new TicketComment { Body = I18n.T("Tạo từ cuộc trò chuyện {0} ({1}).", c.Number, c.Channel.GetDisplayName()), IsSystem = true, IsInternal = true, AuthorId = CurrentUserId, CreatedAt = DateTime.Now });
        Db.Tickets.Add(t);
        await TicketWork.SyncAsync(Db, t, false);
        await Db.SaveChangesAsync();
        c.TicketId = t.Id;
        Db.ConversationMessages.Add(new ConversationMessage { ConversationId = id, Direction = MessageDirection.System, AuthorId = CurrentUserId, Body = I18n.T("Tạo phiếu hỗ trợ {0}.", t.Number), CreatedAt = DateTime.Now });
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã tạo phiếu hỗ trợ {0}.", t.Number);
        return Back(id);
    }

    // ================== Cài đặt ==================

    [Authorize(Roles = AppRoles.ManagerGroup)]
    public async Task<IActionResult> Settings()
    {
        var s = await _inbox.SettingsAsync();
        ViewBag.ToInbox = (await HttpContext.RequestServices.GetRequiredService<InboundService>().SettingsAsync()).ToInbox;
        return View(s);
    }

    [Authorize(Roles = AppRoles.ManagerGroup)]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Settings(InboxSettings model, bool regenerate)
    {
        var store = HttpContext.RequestServices.GetRequiredService<SettingsStore>();
        var s = await _inbox.SettingsAsync();
        s.FirstResponseMinutes = Math.Clamp(model.FirstResponseMinutes, 5, 7 * 24 * 60);
        s.ChatEnabled = model.ChatEnabled;
        s.ChatTitle = InboxService.Cut(string.IsNullOrWhiteSpace(model.ChatTitle) ? s.ChatTitle : model.ChatTitle.Trim(), 60)!;
        s.Greeting = InboxService.Cut(string.IsNullOrWhiteSpace(model.Greeting) ? s.Greeting : model.Greeting.Trim(), 300)!;
        s.AllowedDomains = InboxService.Cut(model.AllowedDomains?.Trim(), 500);
        s.Color = System.Text.RegularExpressions.Regex.IsMatch(model.Color ?? "", "^#[0-9a-fA-F]{6}$") ? model.Color! : s.Color;
        s.AskPhone = model.AskPhone;
        if (regenerate || string.IsNullOrEmpty(s.ChatKey)) s.ChatKey = InboxSettings.NewKey();
        await store.SaveAsync(InboxSettings.Key, s);
        TempData["Success"] = regenerate ? I18n.T("Đã đổi mã nhúng – đoạn mã cũ trên website sẽ ngừng hoạt động.") : I18n.T("Đã lưu cài đặt Hộp thư.");
        return RedirectToAction(nameof(Settings));
    }
}

using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CRM.Web.Data;
using CRM.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Infrastructure;

/// <summary>Cấu hình hộp thư hợp nhất và khung chat website (AppSettings "inbox")</summary>
public class InboxSettings
{
    public const string Key = "inbox";
    /// <summary>Hạn phản hồi đầu tiên cho cuộc trò chuyện mới (phút)</summary>
    public int FirstResponseMinutes { get; set; } = 60;

    // ---- Chat website ----
    public bool ChatEnabled { get; set; }
    /// <summary>Mã công khai trong đoạn mã nhúng; đổi mã thì đoạn nhúng cũ ngừng hoạt động</summary>
    public string ChatKey { get; set; } = "";
    public string ChatTitle { get; set; } = "Hỗ trợ trực tuyến";
    public string Greeting { get; set; } = "Xin chào! Chúng tôi có thể giúp gì cho bạn?";
    /// <summary>Tên miền được nhúng khung chat (mỗi dòng một tên miền; trống = mọi trang)</summary>
    public string? AllowedDomains { get; set; }
    public string Color { get; set; } = "#3B4FD8";
    public bool AskPhone { get; set; } = true;

    public List<string> Domains() => (AllowedDomains ?? "").Split(new[] { '\n', ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries)
        .Select(d => Regex.Replace(d.Trim().ToLowerInvariant(), @"^https?://", "").TrimEnd('/')).Where(d => d.Length > 0).Distinct().ToList();

    public static string NewKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
}

/// <summary>
/// Hộp thư hợp nhất: nhận tin từ mọi kênh (email, chat website; sau này Zalo, Facebook, SMS) vào cuộc trò chuyện,
/// tự nhận diện người gửi theo email / số điện thoại (định danh xuyên kênh), trả lời qua đúng kênh.
/// </summary>
public class InboxService
{
    private static readonly Regex NumberRx = new(@"\[(HT-\d{4}-\d{3,})\]", RegexOptions.IgnoreCase);
    private readonly CrmDbContext _db;
    private readonly NotificationService _notify;
    private readonly EmailService _mail;
    private readonly SettingsStore _settings;

    public InboxService(CrmDbContext db, NotificationService notify, EmailService mail, SettingsStore settings)
    {
        _db = db; _notify = notify; _mail = mail; _settings = settings;
    }

    public Task<InboxSettings> SettingsAsync() => _settings.GetAsync<InboxSettings>(InboxSettings.Key);

    /// <summary>Mã cuộc trò chuyện trong tiêu đề email "[HT-2026-0001] ..."</summary>
    public static string? NumberIn(string? subject) => NumberRx.Match(subject ?? "") is { Success: true } m ? m.Groups[1].Value.ToUpperInvariant() : null;

    /// <summary>Định danh khách chat website: mã băm của mã bí mật lưu ở trình duyệt khách (CSDL lộ cũng không giả mạo được)</summary>
    public static string WebChatId(string token) => "w:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant()[..40];

    // ================== Định danh xuyên kênh ==================

    /// <summary>Tìm hoặc tạo danh tính trên kênh; danh tính chưa gắn thì tự nhận diện theo email / số điện thoại</summary>
    public async Task<ChannelIdentity> IdentityAsync(ChannelType channel, string externalId, string? name, string? email, string? phone, CancellationToken ct = default)
    {
        externalId = Cut(externalId.Trim(), 200)!;
        var i = await _db.ChannelIdentities.FirstOrDefaultAsync(x => x.Channel == channel && x.ExternalId == externalId, ct);
        if (i == null) _db.ChannelIdentities.Add(i = new ChannelIdentity { Channel = channel, ExternalId = externalId, CreatedAt = DateTime.Now });
        if (!string.IsNullOrWhiteSpace(name)) i.DisplayName = Cut(name.Trim(), 150);
        if (!string.IsNullOrWhiteSpace(email)) i.Email = Cut(ImportService.EmailKey(email), 150);
        if (!string.IsNullOrWhiteSpace(phone)) i.Phone = Cut(phone.Trim(), 30);
        i.LastSeenAt = DateTime.Now;
        if (i.CustomerId == null && i.ContactId == null && i.LeadId == null) await AutoLinkAsync(i, ct);
        return i;
    }

    /// <summary>
    /// Nhận diện người gửi: danh tính khác (kênh khác) cùng email / SĐT đã được gắn → dùng lại; sau đó tìm người liên hệ,
    /// khách hàng, lead theo email rồi theo số điện thoại.
    /// </summary>
    public async Task AutoLinkAsync(ChannelIdentity i, CancellationToken ct = default)
    {
        var email = string.IsNullOrWhiteSpace(i.Email) ? null : ImportService.EmailKey(i.Email);
        var phoneKey = ImportService.PhoneKey(i.Phone);
        if (email != null)
        {
            var other = await _db.ChannelIdentities.AsNoTracking().Where(x => x.Id != i.Id && x.Email == email && (x.CustomerId != null || x.ContactId != null || x.LeadId != null))
                .OrderByDescending(x => x.LastSeenAt).FirstOrDefaultAsync(ct);
            if (other != null) { Link(i, other.CustomerId, other.ContactId, other.LeadId); return; }
            var contact = await _db.Contacts.IgnoreQueryFilters().AsNoTracking().Where(c => c.Email == email && c.AnonymizedAt == null)
                .OrderByDescending(c => c.IsPrimary).Select(c => new { c.Id, c.CustomerId }).FirstOrDefaultAsync(ct);
            if (contact != null) { Link(i, contact.CustomerId, contact.Id, null); return; }
            var customer = await _db.Customers.IgnoreQueryFilters().AsNoTracking().Where(c => c.Email == email && c.AnonymizedAt == null).Select(c => (int?)c.Id).FirstOrDefaultAsync(ct);
            if (customer != null) { Link(i, customer, null, null); return; }
            var lead = await _db.Leads.IgnoreQueryFilters().AsNoTracking().Where(l => l.Email == email && l.AnonymizedAt == null)
                .OrderByDescending(l => l.Id).Select(l => new { l.Id, l.ConvertedCustomerId }).FirstOrDefaultAsync(ct);
            if (lead != null) { Link(i, lead.ConvertedCustomerId, null, lead.ConvertedCustomerId == null ? lead.Id : null); return; }
        }
        if (phoneKey.Length == 9)
        {
            // Số điện thoại lưu nhiều định dạng: lọc thô theo 4 số cuối rồi so 9 số cuối
            var tail = phoneKey[^4..];
            var contact = (await _db.Contacts.IgnoreQueryFilters().AsNoTracking().Where(c => c.Phone != null && c.Phone.Contains(tail) && c.AnonymizedAt == null)
                    .Select(c => new { c.Id, c.CustomerId, c.Phone, c.IsPrimary }).ToListAsync(ct))
                .Where(c => ImportService.PhoneKey(c.Phone) == phoneKey).OrderByDescending(c => c.IsPrimary).FirstOrDefault();
            if (contact != null) { Link(i, contact.CustomerId, contact.Id, null); return; }
            var customer = (await _db.Customers.IgnoreQueryFilters().AsNoTracking().Where(c => c.Phone != null && c.Phone.Contains(tail) && c.AnonymizedAt == null)
                    .Select(c => new { c.Id, c.Phone }).ToListAsync(ct)).FirstOrDefault(c => ImportService.PhoneKey(c.Phone) == phoneKey);
            if (customer != null) { Link(i, customer.Id, null, null); return; }
            var lead = (await _db.Leads.IgnoreQueryFilters().AsNoTracking().Where(l => l.Phone != null && l.Phone.Contains(tail) && l.AnonymizedAt == null)
                    .Select(l => new { l.Id, l.Phone, l.ConvertedCustomerId }).ToListAsync(ct)).FirstOrDefault(l => ImportService.PhoneKey(l.Phone) == phoneKey);
            if (lead != null) Link(i, lead.ConvertedCustomerId, null, lead.ConvertedCustomerId == null ? lead.Id : null);
        }
    }

    private static void Link(ChannelIdentity i, int? customerId, int? contactId, int? leadId)
    {
        i.CustomerId = customerId; i.ContactId = contactId; i.LeadId = leadId;
    }

    /// <summary>Gắn tay danh tính (và các cuộc trò chuyện của nó) với người liên hệ / khách hàng / lead</summary>
    public async Task LinkAsync(ChannelIdentity i, int? customerId, int? contactId, int? leadId, CancellationToken ct = default)
    {
        Link(i, customerId, contactId, leadId);
        foreach (var c in await _db.Conversations.Where(c => c.IdentityId == i.Id).ToListAsync(ct))
        {
            c.CustomerId = customerId; c.ContactId = contactId; c.LeadId = leadId;
        }
    }

    // ================== Nhận / gửi tin ==================

    /// <summary>
    /// Ghi tin khách gửi: ghép vào cuộc trò chuyện theo mã trong tiêu đề, hoặc cuộc trò chuyện đang mở của danh tính; không có thì tạo mới.
    /// Trả về (cuộc trò chuyện, có phải mới tạo).
    /// </summary>
    public async Task<(Conversation Conversation, bool Created)> InboundAsync(ChannelIdentity identity, ChannelType channel, string body, string? subject,
        string? number = null, string? externalId = null, string? authorName = null, CancellationToken ct = default)
    {
        var now = DateTime.Now;
        if (externalId != null && await _db.ConversationMessages.AnyAsync(m => m.ExternalId == externalId, ct))
            return (await _db.Conversations.FirstAsync(c => c.Messages.Any(m => m.ExternalId == externalId), ct), false);
        if (identity.Id == 0) await _db.SaveChangesAsync(ct);

        Conversation? conv = null;
        if (number != null) conv = await _db.Conversations.FirstOrDefaultAsync(c => c.Number == number, ct);
        if (conv == null)
        {
            // Email: tiếp tục luồng đang mở trong 14 ngày; chat website: phiên đang mở
            var since = channel == ChannelType.Email ? now.AddDays(-14) : DateTime.MinValue;
            conv = await _db.Conversations.Where(c => c.IdentityId == identity.Id && c.Channel == channel && c.Status != ConversationStatus.Closed && c.LastMessageAt >= since)
                .OrderByDescending(c => c.LastMessageAt).FirstOrDefaultAsync(ct);
        }
        var created = conv == null;
        if (conv == null)
        {
            var s = await SettingsAsync();
            conv = new Conversation
            {
                Number = await NextNumberAsync(ct), Channel = channel, IdentityId = identity.Id, Subject = Cut(subject?.Trim(), 200),
                Status = ConversationStatus.New, CustomerId = identity.CustomerId, ContactId = identity.ContactId, LeadId = identity.LeadId,
                CreatedAt = now, LastMessageAt = now, FirstResponseDueAt = now.AddMinutes(Math.Clamp(s.FirstResponseMinutes, 5, 7 * 24 * 60))
            };
            _db.Conversations.Add(conv);
        }
        else if (conv.Status is ConversationStatus.Pending or ConversationStatus.Closed)
        {
            conv.Messages.Add(new ConversationMessage { Direction = MessageDirection.System, Body = I18n.T("Khách nhắn lại – chuyển {0} → {1}.", conv.Status.GetDisplayName(), ConversationStatus.Open.GetDisplayName()), CreatedAt = now });
            conv.Status = ConversationStatus.Open; conv.ClosedAt = null;
        }
        conv.Messages.Add(new ConversationMessage
        {
            Direction = MessageDirection.Inbound, Body = Cut(string.IsNullOrWhiteSpace(body) ? "(…)" : body.Trim(), 4000)!,
            AuthorName = Cut(authorName ?? identity.DisplayName, 150), ExternalId = Cut(externalId, 300), CreatedAt = now
        });
        conv.LastMessageAt = now; conv.LastInboundAt = now; conv.HasUnread = true;
        await _db.SaveChangesAsync(ct);

        var who = identity.DisplayName ?? identity.Email ?? identity.Phone ?? conv.Number;
        var url = $"/Inbox?id={conv.Id}";
        if (conv.AssignedToId.HasValue)
            _notify.Add(conv.AssignedToId, "inbox", I18n.T("Tin nhắn mới từ {0} ({1})", who, channel.GetDisplayName()), url, null, Cut(body, 200), key: "inbox:" + conv.Id + ":" + now.Ticks);
        else if (created)
            foreach (var uid in await _db.Users.Where(u => u.IsActive && (u.Role == AppRoles.Support || u.Role == AppRoles.Manager)).Select(u => u.Id).ToListAsync(ct))
                _notify.Add(uid, "inbox", I18n.T("Cuộc trò chuyện mới ({0}) từ {1}", channel.GetDisplayName(), who), url, null, Cut(body, 200));
        await _db.SaveChangesAsync(ct);
        return (conv, created);
    }

    /// <summary>Nhân viên trả lời (gửi qua kênh của cuộc trò chuyện) hoặc ghi chú nội bộ</summary>
    public async Task<ConversationMessage> ReplyAsync(Conversation c, int userId, string body, bool note, CancellationToken ct = default)
    {
        var now = DateTime.Now;
        var msg = new ConversationMessage { ConversationId = c.Id, Direction = note ? MessageDirection.Note : MessageDirection.Outbound, Body = Cut(body.Trim(), 4000)!, AuthorId = userId, CreatedAt = now };
        _db.ConversationMessages.Add(msg);
        c.HasUnread = false;
        if (!note)
        {
            c.FirstRespondedAt ??= now;
            c.AssignedToId ??= userId;
            if (c.Status is ConversationStatus.New or ConversationStatus.Open) c.Status = ConversationStatus.Pending;
            c.LastMessageAt = now;
            if (c.Channel == ChannelType.Email)
            {
                var identity = await _db.ChannelIdentities.AsNoTracking().FirstAsync(i => i.Id == c.IdentityId, ct);
                var to = identity.Email ?? identity.ExternalId;
                if (EmailService.IsValidList(to))
                {
                    var staff = await _db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.FullName).FirstOrDefaultAsync(ct);
                    var subject = $"[{c.Number}] " + (string.IsNullOrWhiteSpace(c.Subject) ? I18n.T("Phản hồi từ bộ phận chăm sóc khách hàng") : c.Subject);
                    var mail = _mail.Queue(to, subject, EmailService.ToHtml(msg.Body + "\n\n" + I18n.T("Trân trọng,") + "\n" + staff)
                        + $"<p style=\"color:#6b7280;font-size:12px\">{I18n.T("Vui lòng trả lời email này (giữ nguyên tiêu đề) để tiếp tục trao đổi.")}</p>",
                        nameof(Conversation), c.Id, c.CustomerId, userId);
                    await _db.SaveChangesAsync(ct);
                    msg.EmailMessageId = mail.Id;
                }
            }
        }
        await _db.SaveChangesAsync(ct);
        return msg;
    }

    // ================== Phân quyền ==================

    /// <summary>
    /// Cuộc trò chuyện người dùng được xem: quản lý và bộ phận CSKH xem tất cả; nhân viên khác xem cuộc được giao
    /// hoặc của khách hàng / lead mình phụ trách.
    /// </summary>
    public IQueryable<Conversation> Visible(ClaimsPrincipal user)
    {
        var q = _db.Conversations.AsQueryable();
        if (user.IsSupportDesk()) return q;
        var me = user.GetUserId();
        return q.Where(c => c.AssignedToId == me
            || (c.CustomerId != null && _db.Customers.Any(k => k.Id == c.CustomerId && k.OwnerId == me))
            || (c.LeadId != null && _db.Leads.Any(l => l.Id == c.LeadId && l.OwnerId == me)));
    }

    private async Task<string> NextNumberAsync(CancellationToken ct)
    {
        var prefix = $"HT-{DateTime.Today:yyyy}-";
        var n = await _db.Conversations.CountAsync(x => x.Number.StartsWith(prefix), ct) + 1;
        string no;
        do no = $"{prefix}{n++:0000}"; while (await _db.Conversations.AnyAsync(x => x.Number == no, ct) || _db.Conversations.Local.Any(x => x.Number == no));
        return no;
    }

    public static string? Cut(string? s, int max) => s == null ? null : s.Length > max ? s[..(max - 1)] + "…" : s;
}

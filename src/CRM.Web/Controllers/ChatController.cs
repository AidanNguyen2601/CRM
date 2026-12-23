using System.Security.Cryptography;
using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

/// <summary>
/// Khung chat website (công khai, không cần đăng nhập). Website nhúng wwwroot/js/crm-chat.js → mở iframe /chat/frame.
/// Khách được nhận diện bằng mã bí mật lưu trong trình duyệt (CSDL chỉ lưu mã băm). Giới hạn lượt gọi theo IP.
/// </summary>
[AllowAnonymous]
[Route("chat")]
[EnableRateLimiting(RatePolicy)]
public class ChatController : Controller
{
    public const string RatePolicy = "chat";
    private readonly CrmDbContext _db;
    private readonly InboxService _inbox;
    public ChatController(CrmDbContext db, InboxService inbox) { _db = db; _inbox = inbox; }

    public record StartInput(string? K, string? Name, string? Email, string? Phone, string? Message, string? Website);
    public record SendInput(string? K, string? Token, string? Message);

    private async Task<InboxSettings?> ActiveAsync(string? key)
    {
        var s = await _inbox.SettingsAsync();
        return s.ChatEnabled && !string.IsNullOrEmpty(s.ChatKey) && CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(key ?? ""), System.Text.Encoding.UTF8.GetBytes(s.ChatKey)) ? s : null;
    }

    [HttpGet("frame")]
    public async Task<IActionResult> Frame(string? k)
    {
        var s = await ActiveAsync(k);
        var domains = s?.Domains() ?? new();
        Response.Headers.ContentSecurityPolicy = "frame-ancestors " + (domains.Count == 0 ? "*" : "'self' " + string.Join(" ", domains.SelectMany(d => new[] { "https://" + d, "https://*." + d, "http://" + d })));
        Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        ViewBag.Key = k;
        return View(s);
    }

    [HttpPost("api/start"), IgnoreAntiforgeryToken]
    [RequestSizeLimit(16_000)]
    public async Task<IActionResult> Start([FromBody] StartInput m)
    {
        var s = await ActiveAsync(m.K);
        if (s == null) return NotFound();
        if (!string.IsNullOrEmpty(m.Website)) return Ok(new { token = "", number = "" });   // ô bẫy máy tự động
        var name = m.Name?.Trim(); var email = m.Email?.Trim(); var phone = m.Phone?.Trim(); var text = m.Message?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 150) return Bad(I18n.T("Vui lòng nhập họ tên."));
        if (string.IsNullOrEmpty(email) && string.IsNullOrEmpty(phone)) return Bad(I18n.T("Vui lòng nhập email hoặc số điện thoại để chúng tôi liên hệ lại."));
        if (!string.IsNullOrEmpty(email) && (email.Length > 150 || !EmailService.IsValidList(email) || email.Contains(','))) return Bad(I18n.T("Email không hợp lệ."));
        if (!string.IsNullOrEmpty(phone) && (phone.Length > 30 || ImportService.Digits(phone).Length < 9)) return Bad(I18n.T("Số điện thoại không hợp lệ."));
        if (string.IsNullOrEmpty(text)) return Bad(I18n.T("Vui lòng nhập nội dung."));
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var identity = await _inbox.IdentityAsync(ChannelType.WebChat, InboxService.WebChatId(token), name, email, phone);
        var (conv, _) = await _inbox.InboundAsync(identity, ChannelType.WebChat, Cap(text), null);
        return Ok(new { token, number = conv.Number });
    }

    [HttpPost("api/send"), IgnoreAntiforgeryToken]
    [RequestSizeLimit(16_000)]
    public async Task<IActionResult> Send([FromBody] SendInput m)
    {
        if (await ActiveAsync(m.K) == null) return NotFound();
        var identity = await IdentityAsync(m.Token);
        if (identity == null) return Unauthorized();
        if (string.IsNullOrWhiteSpace(m.Message)) return Bad(I18n.T("Vui lòng nhập nội dung."));
        identity.LastSeenAt = DateTime.Now;
        await _inbox.InboundAsync(identity, ChannelType.WebChat, Cap(m.Message.Trim()), null);
        return Ok(new { ok = true });
    }

    /// <summary>Tin nhắn của phiên chat gần nhất (không gồm ghi chú nội bộ)</summary>
    [HttpGet("api/poll")]
    public async Task<IActionResult> Poll(string? k, string? token, int after = 0)
    {
        if (await ActiveAsync(k) == null) return NotFound();
        var identity = await IdentityAsync(token);
        if (identity == null) return Unauthorized();
        var conv = await _db.Conversations.AsNoTracking().Where(c => c.IdentityId == identity.Id).OrderByDescending(c => c.LastMessageAt).FirstOrDefaultAsync();
        if (conv == null) return Ok(new { messages = Array.Empty<object>() });
        var list = await _db.ConversationMessages.AsNoTracking()
            .Where(x => x.ConversationId == conv.Id && x.Id > after && (x.Direction == MessageDirection.Inbound || x.Direction == MessageDirection.Outbound))
            .OrderBy(x => x.Id).Take(200)
            .Select(x => new { x.Id, dir = x.Direction == MessageDirection.Inbound ? "in" : "out", x.Body, author = x.Direction == MessageDirection.Outbound ? x.Author!.FullName : null, x.CreatedAt })
            .ToListAsync();
        return Ok(new { messages = list.Select(x => new { x.Id, x.dir, body = x.Body, x.author, at = x.CreatedAt.ToString("HH:mm dd/MM") }), closed = conv.Status == ConversationStatus.Closed });
    }

    private async Task<ChannelIdentity?> IdentityAsync(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 64) return null;
        var id = InboxService.WebChatId(token);
        return await _db.ChannelIdentities.FirstOrDefaultAsync(i => i.Channel == ChannelType.WebChat && i.ExternalId == id);
    }

    private static string Cap(string s) => s.Length > 2000 ? s[..2000] : s;
    private ObjectResult Bad(string message) => StatusCode(400, new { message });
}

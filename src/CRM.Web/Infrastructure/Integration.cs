using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using CRM.Web.Data;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CRM.Web.Infrastructure;

// ============================================================
//  Khóa API
// ============================================================

public static class ApiKeys
{
    public const string KeyClaim = "crm:apikey";
    public const string WriteClaim = "crm:apiwrite";

    public static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.Trim())));

    /// <summary>Sinh khóa mới dạng crm_xxxxxxxx… (trả về khóa đầy đủ – chỉ hiển thị một lần)</summary>
    public static string NewKey() => "crm_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    public static string PrefixOf(string key) => key[..Math.Min(12, key.Length)];

    /// <summary>Lấy khóa từ header Authorization: Bearer … hoặc X-Api-Key</summary>
    public static string? FromRequest(HttpRequest r)
    {
        var auth = r.Headers.Authorization.ToString();
        if (auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return auth[7..].Trim();
        var h = r.Headers["X-Api-Key"].ToString();
        return string.IsNullOrWhiteSpace(h) ? null : h.Trim();
    }
}

/// <summary>Xác thực API bằng khóa: người gọi mang quyền + vùng dữ liệu của người dùng gắn với khóa</summary>
public class ApiKeyAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string Scheme = "ApiKey";
    private readonly IServiceScopeFactory _scopes;

    public ApiKeyAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, IServiceScopeFactory scopes)
        : base(options, logger, encoder) => _scopes = scopes;

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var key = ApiKeys.FromRequest(Request);
        if (string.IsNullOrEmpty(key)) return AuthenticateResult.NoResult();
        var hash = ApiKeys.Hash(key);
        // Scope riêng: không khởi tạo phạm vi đơn vị của request bằng người dùng chưa xác thực
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        var k = await db.ApiKeys.AsNoTracking().Include(x => x.User).FirstOrDefaultAsync(x => x.KeyHash == hash);
        if (k == null || !k.IsActive) return AuthenticateResult.Fail(I18n.T("Khóa API không hợp lệ hoặc đã bị thu hồi."));
        if (k.ExpiresAt.HasValue && k.ExpiresAt.Value < DateTime.Now) return AuthenticateResult.Fail(I18n.T("Khóa API đã hết hạn."));
        if (k.User == null || !k.User.IsActive) return AuthenticateResult.Fail(I18n.T("Người dùng gắn với khóa API đã ngừng hoạt động."));

        var ip = Context.Connection.RemoteIpAddress?.ToString();
        var stamp = DateTime.Now;
        await db.ApiKeys.Where(x => x.Id == k.Id).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.LastUsedAt, stamp).SetProperty(x => x.LastUsedIp, ip).SetProperty(x => x.UsageCount, x => x.UsageCount + 1));

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, k.User.Id.ToString()),
            new(ClaimTypes.Name, k.User.Username),
            new(ClaimTypes.Role, k.User.Role),
            new(ClaimsExtensions.FullNameClaim, k.User.FullName),
            new(ApiKeys.KeyClaim, k.Id.ToString())
        };
        if (k.CanWrite) claims.Add(new(ApiKeys.WriteClaim, "1"));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme));
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = 401;
        var failure = (await HandleAuthenticateOnceSafeAsync()).Failure?.Message;
        await Response.WriteAsJsonAsync(new { error = "unauthorized", message = failure ?? I18n.T("Thiếu khóa API (header Authorization: Bearer <khóa> hoặc X-Api-Key).") });
    }

    protected override async Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = 403;
        await Response.WriteAsJsonAsync(new { error = "forbidden", message = I18n.T("Khóa API không có quyền thực hiện thao tác này.") });
    }
}

// ============================================================
//  Dữ liệu trả về qua API / webhook
// ============================================================

public static class ApiMapper
{
    public static object Customer(Customer c) => new
    {
        c.Id, c.Code, c.Name, Type = c.Type.ToString(), Kind = c.Kind.ToString(), Gender = c.Gender?.ToString(), c.BirthDate, c.IdNumber, c.Industry, c.TaxCode, c.Phone, c.Email, c.Website, c.Address, c.City,
        c.EmployeeCount, c.Description, c.OwnerId, c.BranchId, c.HealthScore, RfmSegment = c.RfmSegment?.ToString(), c.RfmScore, c.LoyaltyPoints, c.LoyaltyTierId, c.CreatedAt, c.UpdatedAt
    };

    public static object Contact(Contact c) => new
    {
        c.Id, c.FullName, c.JobTitle, c.CustomerId, c.Email, c.Phone, c.BirthDate, c.IsPrimary, c.ReportsToId,
        BuyingRole = c.BuyingRole?.ToString(), Attitude = c.Attitude?.ToString(), c.RelationshipStrength, c.Notes, c.OwnerId, c.CreatedAt
    };

    public static object Lead(Lead l) => new
    {
        l.Id, l.FullName, l.Company, l.JobTitle, l.Email, l.Phone, Source = l.Source.ToString(), Status = l.Status.ToString(), Rating = l.Rating.ToString(),
        l.EstimatedValue, l.Score, l.Description, l.CampaignId, l.UtmSource, l.UtmMedium, l.UtmCampaign, l.ConsentAt,
        l.ConvertedCustomerId, l.ConvertedOpportunityId, l.ConvertedAt, l.OwnerId, l.CreatedAt
    };

    public static object Opportunity(Opportunity o) => new
    {
        o.Id, o.Name, o.CustomerId, o.ContactId, Stage = o.Stage.ToString(), o.Amount, o.Probability, o.ExpectedCloseDate,
        Source = o.Source?.ToString(), o.CampaignId, o.LostReason, o.Description, o.OwnerId, o.ClosedAt, o.CreatedAt
    };

    private static object Line(SalesLineBase l) => new { l.ProductId, l.Description, l.Unit, l.Quantity, l.UnitPrice, l.LineTotal };

    public static object Contract(Contract c, bool lines = false) => new
    {
        c.Id, c.Number, c.Title, c.CustomerId, c.ContactId, c.OpportunityId, c.SignDate, c.StartDate, c.EndDate, Status = c.Status.ToString(),
        c.SubTotal, c.VatPercent, c.VatAmount, c.Total, BillingCycle = c.BillingCycle.ToString(), c.RecurringAmount, c.OwnerId, c.CreatedAt,
        Lines = lines ? c.Lines.OrderBy(x => x.SortOrder).Select(Line).ToList() : null
    };

    public static object Invoice(Invoice i, bool lines = false) => new
    {
        i.Id, i.Symbol, i.Number, i.InvoiceDate, i.DueDate, i.CustomerId, i.ContractId, Status = i.Status.ToString(),
        i.SubTotal, i.VatPercent, i.VatAmount, i.Total, i.PaidAmount, Outstanding = i.Outstanding, i.OwnerId, i.CreatedAt,
        Lines = lines ? i.Lines.OrderBy(x => x.SortOrder).Select(Line).ToList() : null
    };

    public static object Payment(Payment p) => new
    {
        p.Id, p.Number, p.PaymentDate, p.CustomerId, p.ContractId, p.InvoiceId, p.Amount, p.Method, p.Reference, p.Notes, p.OwnerId, p.CreatedAt
    };

    public static object Ticket(Ticket t) => new
    {
        t.Id, t.Number, t.Subject, t.Description, t.CustomerId, t.ContactId, t.ContractId, t.ProductId, Channel = t.Channel.ToString(),
        t.Category, Priority = t.Priority.ToString(), Status = t.Status.ToString(), t.OwnerId, t.ReporterEmail, t.ResponseDueAt, t.ResolveDueAt, t.CreatedAt, t.UpdatedAt
    };

    public static object Quote(Quote q) => new { q.Id, q.Number, q.CustomerId, q.OpportunityId, Status = q.Status.ToString(), q.Total, q.OwnerId, q.CreatedAt };

    public static object Product(Product p) => new { p.Id, p.Code, p.Name, Type = p.Type.ToString(), p.Category, p.Unit, p.UnitPrice, p.VatPercent, p.Brand };

    public static object? Any(object e) => e switch
    {
        Customer c => Customer(c), Contact c => Contact(c), Lead l => Lead(l), Opportunity o => Opportunity(o), Contract c => Contract(c),
        Invoice i => Invoice(i), Payment p => Payment(p), Ticket t => Ticket(t), Quote q => Quote(q), _ => null
    };
}

// ============================================================
//  Webhook: danh mục sự kiện, thu thập khi lưu, hàng đợi gửi
// ============================================================

public static class WebhookEvents
{
    public static readonly (string Key, string Label)[] All =
    {
        ("customer.created", "Thêm khách hàng"), ("customer.updated", "Sửa khách hàng"),
        ("contact.created", "Thêm người liên hệ"), ("contact.updated", "Sửa người liên hệ"),
        ("lead.created", "Có lead mới"), ("lead.converted", "Lead được chuyển đổi"),
        ("opportunity.created", "Thêm cơ hội"), ("opportunity.stage_changed", "Cơ hội chuyển giai đoạn"),
        ("opportunity.won", "Cơ hội thắng"), ("opportunity.lost", "Cơ hội thua"),
        ("quote.accepted", "Khách chấp nhận báo giá"), ("contract.signed", "Hợp đồng được ký"),
        ("invoice.issued", "Phát hành hoá đơn"), ("invoice.paid", "Hoá đơn đã thu đủ"),
        ("payment.received", "Ghi nhận phiếu thu"),
        ("ticket.created", "Có phiếu hỗ trợ mới"), ("ticket.resolved", "Phiếu hỗ trợ đã giải quyết")
    };

    private static readonly HashSet<string> IgnoredCustomerFields = new()
    {
        nameof(Models.Entities.Customer.HealthScore), nameof(Models.Entities.Customer.HealthUpdatedAt), nameof(Models.Entities.Customer.LoyaltyPoints),
        nameof(Models.Entities.Customer.LoyaltyLifetime), nameof(Models.Entities.Customer.LoyaltyTierId), nameof(Models.Entities.Customer.UpdatedAt)
    };

    private static bool Changed(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry e, string prop, object? to) =>
        e.Property(prop).IsModified && !Equals(e.Property(prop).OriginalValue, e.Property(prop).CurrentValue) && Equals(e.Property(prop).CurrentValue, to);

    /// <summary>Thu thập sự kiện từ các thay đổi sắp lưu (gọi trước SaveChanges)</summary>
    public static List<(string Event, object Entity)> Collect(DbContext db)
    {
        var list = new List<(string, object)>();
        foreach (var e in db.ChangeTracker.Entries())
        {
            var added = e.State == EntityState.Added;
            var modified = e.State == EntityState.Modified;
            if (!added && !modified) continue;
            switch (e.Entity)
            {
                case Customer when added: list.Add(("customer.created", e.Entity)); break;
                case Customer when modified && e.Properties.Any(p => p.IsModified && !IgnoredCustomerFields.Contains(p.Metadata.Name) && !Equals(p.OriginalValue, p.CurrentValue)):
                    list.Add(("customer.updated", e.Entity)); break;
                case Contact when added: list.Add(("contact.created", e.Entity)); break;
                case Contact when modified && e.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue)): list.Add(("contact.updated", e.Entity)); break;
                case Lead when added: list.Add(("lead.created", e.Entity)); break;
                case Lead when modified && Changed(e, nameof(Models.Entities.Lead.Status), LeadStatus.Converted): list.Add(("lead.converted", e.Entity)); break;
                case Opportunity o:
                    if (added) list.Add(("opportunity.created", o));
                    else if (e.Property(nameof(Models.Entities.Opportunity.Stage)).IsModified && !Equals(e.Property(nameof(Models.Entities.Opportunity.Stage)).OriginalValue, o.Stage))
                    {
                        list.Add(("opportunity.stage_changed", o));
                        if (o.Stage == OpportunityStage.ClosedWon) list.Add(("opportunity.won", o));
                        if (o.Stage == OpportunityStage.ClosedLost) list.Add(("opportunity.lost", o));
                    }
                    break;
                case Quote q when q.Status == QuoteStatus.Accepted && (added || Changed(e, nameof(Models.Entities.Quote.Status), QuoteStatus.Accepted)):
                    list.Add(("quote.accepted", q)); break;
                case Contract c when c.Status == ContractStatus.Active && (added || Changed(e, nameof(Models.Entities.Contract.Status), ContractStatus.Active)):
                    list.Add(("contract.signed", c)); break;
                case Invoice i:
                    if (i.Status == InvoiceStatus.Issued && (added || Changed(e, nameof(Models.Entities.Invoice.Status), InvoiceStatus.Issued))
                        && (added || Equals(e.Property(nameof(Models.Entities.Invoice.Status)).OriginalValue, InvoiceStatus.Draft)))
                        list.Add(("invoice.issued", i));
                    if (i.Status == InvoiceStatus.Paid && (added || Changed(e, nameof(Models.Entities.Invoice.Status), InvoiceStatus.Paid))) list.Add(("invoice.paid", i));
                    break;
                case Payment when added: list.Add(("payment.received", e.Entity)); break;
                case Ticket when added: list.Add(("ticket.created", e.Entity)); break;
                case Ticket t when modified && Changed(e, nameof(Models.Entities.Ticket.Status), TicketStatus.Resolved): list.Add(("ticket.resolved", t)); break;
            }
        }
        return list;
    }

    public static string Body(string ev, string? entityType, object? data) =>
        JsonSerializer.Serialize(new { @event = ev, occurredAt = DateTime.Now, entityType, data }, Json);

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Tạo bản ghi gửi cho các webhook đăng ký sự kiện (sau khi đã lưu: thực thể đã có Id). Trả về số bản ghi gửi.</summary>
    public static int Enqueue(CrmDbContext db, List<(string Event, object Entity)> events)
    {
        var subs = WebhookRegistry.Get(db);
        if (subs.Count == 0) return 0;
        var n = 0;
        foreach (var (ev, entity) in events)
        {
            var targets = subs.Where(s => s.Events.Contains("*") || s.Events.Contains(ev)).ToList();
            if (targets.Count == 0) continue;
            var type = entity.GetType().Name;
            var id = (int?)entity.GetType().GetProperty("Id")?.GetValue(entity);
            var body = Body(ev, type, ApiMapper.Any(entity));
            foreach (var s in targets)
            {
                db.WebhookDeliveries.Add(new WebhookDelivery { SubscriptionId = s.Id, Event = ev, EntityType = type, EntityId = id, Payload = body, NextAttemptAt = DateTime.Now, CreatedAt = DateTime.Now });
                n++;
            }
        }
        return n;
    }
}

/// <summary>Bộ nhớ đệm danh sách webhook đang dùng (làm mới mỗi phút hoặc khi cấu hình thay đổi)</summary>
public static class WebhookRegistry
{
    public record Sub(int Id, HashSet<string> Events);
    private static volatile List<Sub>? _subs;
    private static DateTime _loadedAt;

    public static void Invalidate() => _subs = null;

    public static List<Sub> Get(CrmDbContext db)
    {
        var s = _subs;
        if (s != null && DateTime.Now - _loadedAt < TimeSpan.FromMinutes(1)) return s;
        s = db.WebhookSubscriptions.AsNoTracking().Where(x => x.IsActive).Select(x => new { x.Id, x.Events }).ToList()
            .Select(x => new Sub(x.Id, x.Events.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet())).ToList();
        _subs = s; _loadedAt = DateTime.Now;
        return s;
    }
}

public class WebhookService
{
    public const int MaxAttempts = 6;
    public const int DisableAfterFailures = 30;
    private static readonly int[] RetryMinutes = { 1, 5, 30, 120, 360 };
    private readonly CrmDbContext _db;
    private readonly IHttpClientFactory _http;
    private readonly IDataProtector _protector;
    private readonly NotificationService _notify;

    public WebhookService(CrmDbContext db, IHttpClientFactory http, IDataProtectionProvider dp, NotificationService notify)
    {
        _db = db; _http = http; _protector = dp.CreateProtector("CRM.Webhook"); _notify = notify;
    }

    public string ProtectSecret(string plain) => _protector.Protect(plain);
    public string? Secret(WebhookSubscription s) { try { return _protector.Unprotect(s.Secret); } catch { return null; } }
    public static string NewSecret() => "whsec_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(20)).ToLowerInvariant();

    public static string Sign(string secret, string timestamp, string body) =>
        "sha256=" + Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(timestamp + "." + body))).ToLowerInvariant();

    /// <summary>Gửi các bản ghi đến hạn. Trả về số lần gửi đã thực hiện.</summary>
    public async Task<int> DeliverDueAsync(CancellationToken ct)
    {
        var now = DateTime.Now;
        var due = await _db.WebhookDeliveries.Include(d => d.Subscription)
            .Where(d => d.Status == WebhookDeliveryStatus.Pending && (d.NextAttemptAt == null || d.NextAttemptAt <= now))
            .OrderBy(d => d.Id).Take(30).ToListAsync(ct);
        foreach (var d in due) await SendAsync(d, ct);
        if (due.Count > 0) await _db.SaveChangesAsync(ct);
        return due.Count;
    }

    public async Task SendAsync(WebhookDelivery d, CancellationToken ct)
    {
        var s = d.Subscription!;
        d.Attempts++;
        if (!s.IsActive) { d.Status = WebhookDeliveryStatus.Failed; d.Error = "Webhook đã tắt"; d.NextAttemptAt = null; return; }
        try
        {
            var client = _http.CreateClient("webhook");
            var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
            using var req = new HttpRequestMessage(HttpMethod.Post, s.Url) { Content = new StringContent(d.Payload, Encoding.UTF8, "application/json") };
            req.Headers.Add("X-CRM-Event", d.Event);
            req.Headers.Add("X-CRM-Delivery", d.Id.ToString());
            req.Headers.Add("X-CRM-Timestamp", ts);
            var secret = Secret(s);
            if (secret != null) req.Headers.Add("X-CRM-Signature", Sign(secret, ts, d.Payload));
            using var res = await client.SendAsync(req, ct);
            var text = await res.Content.ReadAsStringAsync(ct);
            d.ResponseCode = (int)res.StatusCode;
            d.ResponseBody = text.Length > 1000 ? text[..1000] : text;
            if (res.IsSuccessStatusCode)
            {
                d.Status = WebhookDeliveryStatus.Success; d.DeliveredAt = DateTime.Now; d.Error = null; d.NextAttemptAt = null;
                s.FailCount = 0; s.LastSuccessAt = DateTime.Now;
                return;
            }
            Fail(d, s, $"HTTP {(int)res.StatusCode}");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Fail(d, s, ex.Message);
        }
    }

    private void Fail(WebhookDelivery d, WebhookSubscription s, string error)
    {
        d.Error = error.Length > 500 ? error[..500] : error;
        s.FailCount++; s.LastFailureAt = DateTime.Now; s.LastError = d.Error;
        if (d.Attempts >= MaxAttempts) { d.Status = WebhookDeliveryStatus.Failed; d.NextAttemptAt = null; }
        else d.NextAttemptAt = DateTime.Now.AddMinutes(RetryMinutes[Math.Min(d.Attempts - 1, RetryMinutes.Length - 1)]);
        if (s.FailCount >= DisableAfterFailures && s.IsActive)
        {
            s.IsActive = false;
            WebhookRegistry.Invalidate();
            foreach (var admin in _db.Users.AsNoTracking().Where(u => u.Role == AppRoles.Admin && u.IsActive).Select(u => u.Id).ToList())
                _notify.Add(admin, "alert", I18n.T("Webhook \"{0}\" đã tự tắt sau {1} lần gửi lỗi liên tiếp: {2}", s.Name, s.FailCount, d.Error), "/Integrations", key: $"webhook-off:{s.Id}:{DateTime.Today:yyyyMMdd}");
        }
    }

    /// <summary>Xóa lịch sử gửi cũ hơn 30 ngày</summary>
    public Task<int> CleanupAsync(CancellationToken ct) =>
        _db.WebhookDeliveries.Where(d => d.CreatedAt < DateTime.Now.AddDays(-30) && d.Status != WebhookDeliveryStatus.Pending).ExecuteDeleteAsync(ct);
}

/// <summary>Tác vụ nền gửi webhook: mỗi 10 giây gửi các sự kiện đến hạn, thử lại theo lịch 1 – 5 – 30 phút – 2 – 6 giờ</summary>
public class WebhookWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<WebhookWorker> _log;
    public WebhookWorker(IServiceScopeFactory scopes, ILogger<WebhookWorker> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromSeconds(20), ct);
        var lastCleanup = DateTime.MinValue;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var svc = scope.ServiceProvider.GetRequiredService<WebhookService>();
                await svc.DeliverDueAsync(ct);
                if (DateTime.Now - lastCleanup > TimeSpan.FromHours(6)) { await svc.CleanupAsync(ct); lastCleanup = DateTime.Now; }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested) { _log.LogWarning(ex, "Lỗi gửi webhook"); }
            try { await Task.Delay(TimeSpan.FromSeconds(10), ct); } catch (OperationCanceledException) { break; }
        }
    }
}

using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using CRM.Web.Data;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CRM.Web.Infrastructure;

/// <summary>
/// Phiên đăng nhập của ứng dụng di động: chuỗi mã hoá (DataProtection) có hạn, không lưu trong CSDL.
/// Token mất hiệu lực khi hết hạn, khi người dùng bị ngưng hoạt động hoặc đổi mật khẩu.
/// </summary>
public class MobileTokens
{
    public const string Prefix = "m1.";
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);
    private readonly ITimeLimitedDataProtector _protector;

    public MobileTokens(IDataProtectionProvider dp) => _protector = dp.CreateProtector("CRM.Mobile").ToTimeLimitedDataProtector();

    private static string Stamp(AppUser u) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(u.PasswordHash)))[..16];

    public string Issue(AppUser u) => Prefix + _protector.Protect($"{u.Id}|{Stamp(u)}", Lifetime);

    public int? ReadUserId(string token, out string stamp)
    {
        stamp = "";
        try
        {
            var parts = _protector.Unprotect(token[Prefix.Length..]).Split('|');
            stamp = parts[1];
            return int.Parse(parts[0]);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or IndexOutOfRangeException) { return null; }
    }

    public bool Matches(AppUser u, string stamp) => Stamp(u) == stamp;
}

/// <summary>Xác thực ứng dụng di động (Authorization: Bearer m1.…): mang đúng quyền và vùng dữ liệu của người đăng nhập</summary>
public class MobileAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string Scheme = "Mobile";
    private readonly IServiceScopeFactory _scopes;
    private readonly MobileTokens _tokens;

    public MobileAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, IServiceScopeFactory scopes, MobileTokens tokens)
        : base(options, logger, encoder) { _scopes = scopes; _tokens = tokens; }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var token = ApiKeys.FromRequest(Request);
        if (token == null || !token.StartsWith(MobileTokens.Prefix, StringComparison.Ordinal)) return AuthenticateResult.NoResult();
        var id = _tokens.ReadUserId(token, out var stamp);
        if (id == null) return AuthenticateResult.Fail("expired");
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (u == null || !u.IsActive || !_tokens.Matches(u, stamp)) return AuthenticateResult.Fail("revoked");

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, u.Id.ToString()),
            new(ClaimTypes.Name, u.Username),
            new(ClaimTypes.Role, u.Role),
            new(ClaimsExtensions.FullNameClaim, u.FullName),
            new(ApiKeys.WriteClaim, "1")
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        // API chấp nhận cả khóa API lẫn token di động: chỉ một bên ghi nội dung trả lời
        if (Response.HasStarted) return Task.CompletedTask;
        Response.StatusCode = 401;
        return Response.WriteAsJsonAsync(new { error = "unauthorized", message = I18n.T("Phiên đăng nhập đã hết hạn, vui lòng đăng nhập lại.") });
    }
}

/// <summary>Người dùng di động thuộc vai trò bị che dữ liệu cá nhân: che số điện thoại / email trong kết quả trả về</summary>
public class MobileMaskFilter : IAsyncResultFilter
{
    private readonly PrivacyMask _mask;
    public MobileMaskFilter(PrivacyMask mask) => _mask = mask;

    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        if (context.HttpContext.User.Identity?.AuthenticationType == MobileAuthHandler.Scheme
            && context.Result is ObjectResult { Value: { } value } result && _mask.Masked)
        {
            var node = JsonSerializer.SerializeToNode(value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Walk(node);
            result.Value = node;
            result.DeclaredType = typeof(JsonNode);
        }
        await next();
    }

    private static void Walk(JsonNode? node)
    {
        if (node is JsonArray a) { foreach (var item in a) Walk(item); return; }
        if (node is not JsonObject o) return;
        foreach (var (key, child) in o.ToList())
        {
            if (child is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s))
            {
                if (key.EndsWith("phone", StringComparison.OrdinalIgnoreCase)) o[key] = PrivacyMask.MaskPhone(s);
                else if (key.EndsWith("email", StringComparison.OrdinalIgnoreCase)) o[key] = PrivacyMask.MaskEmail(s);
                else if (key.Equals("idNumber", StringComparison.OrdinalIgnoreCase)) o[key] = PrivacyMask.MaskIdNumber(s);
            }
            else Walk(child);
        }
    }
}

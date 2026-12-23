using System.ComponentModel.DataAnnotations;
using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers.Api;

/// <summary>
/// REST API v1. Xác thực bằng khóa API (Authorization: Bearer crm_…). Mỗi khóa chạy với quyền chức năng và vùng dữ liệu
/// của người dùng gắn với khóa; khóa chỉ đọc không gọi được POST / PATCH. Giới hạn 120 lượt / phút / khóa.
/// </summary>
[ApiController]
[Authorize(AuthenticationSchemes = ApiKeyAuthHandler.Scheme + "," + MobileAuthHandler.Scheme)]
[ServiceFilter(typeof(MobileMaskFilter))]
[EnableRateLimiting(ApiBase.RatePolicy)]
[Produces("application/json")]
public abstract class ApiBase : ControllerBase
{
    public const string RatePolicy = "api";
    protected readonly CrmDbContext Db;
    protected ApiBase(CrmDbContext db) => Db = db;

    protected int UserId => User.GetUserId();
    protected bool CanWrite => User.HasClaim(ApiKeys.WriteClaim, "1");

    /// <summary>Kiểm tra quyền chức năng (module.op) và quyền ghi của khóa; null = được phép</summary>
    protected IActionResult? Need(string module, string op)
    {
        if (op != PermissionService.View && !CanWrite) return Error(403, "read_only_key", I18n.T("Khóa API chỉ có quyền đọc."));
        var perms = HttpContext.RequestServices.GetRequiredService<PermissionService>();
        return perms.Can(User, module + "." + op) ? null : Error(403, "forbidden", I18n.T("Người dùng của khóa API không có quyền \"{0}\" với chức năng này.", PermissionService.OpLabel(op)));
    }

    protected ObjectResult Error(int status, string code, string message, object? details = null) =>
        StatusCode(status, new { error = code, message, details });

    protected IActionResult NotFoundError() => Error(404, "not_found", I18n.T("Không tìm thấy bản ghi hoặc không thuộc vùng dữ liệu của khóa API."));

    protected static (int Page, int Size) Paging(int page, int pageSize) => (Math.Max(1, page), Math.Clamp(pageSize, 1, 100));

    protected static async Task<object> PageAsync<T>(IQueryable<T> q, int page, int pageSize, Func<T, object> map)
    {
        var (p, s) = Paging(page, pageSize);
        var total = await q.CountAsync();
        var items = await q.Skip((p - 1) * s).Take(s).ToListAsync();
        return new { data = items.Select(map), page = p, pageSize = s, total };
    }

    protected static bool TryEnum<T>(string? value, out T result) where T : struct, Enum
    {
        result = default;
        return !string.IsNullOrWhiteSpace(value) && Enum.TryParse(value.Trim(), true, out result) && Enum.IsDefined(result);
    }

    /// <summary>Người phụ trách: quản lý được chỉ định người khác trong phạm vi; nhân viên luôn là chính mình</summary>
    protected async Task<int?> OwnerAsync(int? requested)
    {
        if (requested == null || !User.SeesAll()) return UserId;
        return await Db.UsersInScope.AnyAsync(u => u.Id == requested && u.IsActive) ? requested : UserId;
    }

    protected IActionResult? Validate(object entity)
    {
        var results = new List<ValidationResult>();
        if (Validator.TryValidateObject(entity, new ValidationContext(entity), results, true)) return null;
        return Error(400, "validation_failed", I18n.T("Dữ liệu không hợp lệ."), results.Select(r => new { fields = r.MemberNames, message = r.ErrorMessage }));
    }
}

[Route("api/v1")]
public class MeApiController : ApiBase
{
    public MeApiController(CrmDbContext db) : base(db) { }

    /// <summary>Thông tin khóa API và người dùng đang dùng</summary>
    [HttpGet("me")]
    public async Task<IActionResult> Me()
    {
        var user = new { id = UserId, username = User.Identity!.Name, fullName = User.GetFullName(), role = User.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value };
        if (User.FindFirst(ApiKeys.KeyClaim) is not { } claim) return Ok(new { user });   // ứng dụng di động
        var keyId = int.Parse(claim.Value);
        var key = await Db.ApiKeys.AsNoTracking().FirstAsync(k => k.Id == keyId);
        return Ok(new { user, key = new { key.Id, key.Name, key.Prefix, canWrite = key.CanWrite, key.ExpiresAt }, events = WebhookEvents.All.Select(e => e.Key) });
    }
}

// ---------------- Khách hàng ----------------

public class CustomerInput
{
    [StringLength(20)] public string? Code { get; set; }
    [StringLength(200)] public string? Name { get; set; }
    public string? Type { get; set; }
    /// <summary>Business / Individual</summary>
    public string? Kind { get; set; }
    public string? Gender { get; set; }
    public DateTime? BirthDate { get; set; }
    [StringLength(20)] public string? IdNumber { get; set; }
    [StringLength(100)] public string? Industry { get; set; }
    [StringLength(20)] public string? TaxCode { get; set; }
    [StringLength(20)] public string? Phone { get; set; }
    [EmailAddress, StringLength(150)] public string? Email { get; set; }
    [StringLength(200)] public string? Website { get; set; }
    [StringLength(300)] public string? Address { get; set; }
    [StringLength(100)] public string? City { get; set; }
    public int? EmployeeCount { get; set; }
    [StringLength(2000)] public string? Description { get; set; }
    public int? OwnerId { get; set; }
}

[Route("api/v1/customers")]
public class CustomersApiController : ApiBase
{
    public CustomersApiController(CrmDbContext db) : base(db) { }

    [HttpGet]
    public async Task<IActionResult> List(string? q, string? type, int? ownerId, DateTime? updatedSince, int page = 1, int pageSize = 50)
    {
        if (Need("Customers", PermissionService.View) is { } deny) return deny;
        var query = Db.Customers.VisibleTo(User, Db).AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(c => c.Name.Contains(q) || c.Code.Contains(q) || (c.TaxCode != null && c.TaxCode.Contains(q)) || (c.Email != null && c.Email.Contains(q)) || (c.Phone != null && c.Phone.Contains(q)));
        if (TryEnum<CustomerType>(type, out var t)) query = query.Where(c => c.Type == t);
        if (ownerId.HasValue) query = query.Where(c => c.OwnerId == ownerId);
        if (updatedSince.HasValue) query = query.Where(c => (c.UpdatedAt ?? c.CreatedAt) >= updatedSince);
        return Ok(await PageAsync(query.OrderBy(c => c.Id), page, pageSize, ApiMapper.Customer));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        if (Need("Customers", PermissionService.View) is { } deny) return deny;
        var c = await Db.Customers.VisibleTo(User, Db).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return c == null ? NotFoundError() : Ok(ApiMapper.Customer(c));
    }

    [HttpPost]
    public async Task<IActionResult> Create(CustomerInput m)
    {
        if (Need("Customers", PermissionService.Create) is { } deny) return deny;
        if (string.IsNullOrWhiteSpace(m.Name)) return Error(400, "validation_failed", I18n.T("Vui lòng nhập tên khách hàng"));
        var c = new Customer { Type = CustomerType.Prospect, CreatedAt = DateTime.Now };
        Apply(m, c);
        if (string.IsNullOrWhiteSpace(m.Code))
        {
            var n = await Db.Customers.IgnoreQueryFilters().CountAsync() + 1;
            c.Code = $"KH{n:0000}";
            while (await Db.Customers.IgnoreQueryFilters().AnyAsync(x => x.Code == c.Code)) c.Code = $"KH{++n:0000}";
        }
        else if (await Db.Customers.IgnoreQueryFilters().AnyAsync(x => x.Code == m.Code)) return Error(409, "duplicate_code", I18n.T("Mã khách hàng đã tồn tại."));
        c.OwnerId = await OwnerAsync(m.OwnerId);
        if (await CheckPersonAsync(c) is { } badPerson) return badPerson;
        if (Validate(c) is { } bad) return bad;
        Db.Customers.Add(c);
        await Db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = c.Id }, ApiMapper.Customer(c));
    }

    [HttpPatch("{id:int}")]
    public async Task<IActionResult> Update(int id, CustomerInput m)
    {
        if (Need("Customers", PermissionService.Edit) is { } deny) return deny;
        var c = await Db.Customers.VisibleTo(User, Db).FirstOrDefaultAsync(x => x.Id == id);
        if (c == null || !User.CanAccess(c)) return NotFoundError();
        if (!string.IsNullOrWhiteSpace(m.Code) && m.Code != c.Code && await Db.Customers.IgnoreQueryFilters().AnyAsync(x => x.Code == m.Code))
            return Error(409, "duplicate_code", I18n.T("Mã khách hàng đã tồn tại."));
        Apply(m, c);
        if (m.OwnerId.HasValue && User.SeesAll()) c.OwnerId = await OwnerAsync(m.OwnerId);
        c.UpdatedAt = DateTime.Now;
        if (await CheckPersonAsync(c) is { } badPerson) return badPerson;
        if (Validate(c) is { } bad) return bad;
        await Db.SaveChangesAsync();
        return Ok(ApiMapper.Customer(c));
    }

    private static void Apply(CustomerInput m, Customer c)
    {
        if (!string.IsNullOrWhiteSpace(m.Code)) c.Code = m.Code.Trim();
        if (!string.IsNullOrWhiteSpace(m.Name)) c.Name = m.Name.Trim();
        if (TryEnum<CustomerType>(m.Type, out var t)) c.Type = t;
        if (m.Industry != null) c.Industry = m.Industry;
        if (m.TaxCode != null) c.TaxCode = m.TaxCode;
        if (m.Phone != null) c.Phone = m.Phone;
        if (m.Email != null) c.Email = m.Email;
        if (m.Website != null) c.Website = m.Website;
        if (m.Address != null) c.Address = m.Address;
        if (m.City != null) c.City = m.City;
        if (m.EmployeeCount != null) c.EmployeeCount = m.EmployeeCount;
        if (m.Description != null) c.Description = m.Description;
        if (TryEnum<CustomerKind>(m.Kind, out var k)) c.Kind = k;
        if (TryEnum<Gender>(m.Gender, out var g)) c.Gender = g;
        if (m.BirthDate.HasValue) c.BirthDate = m.BirthDate.Value.Date;
        if (m.IdNumber != null) c.IdNumber = string.IsNullOrWhiteSpace(m.IdNumber) ? null : new string(m.IdNumber.Where(ch => !char.IsWhiteSpace(ch) && ch != '.').ToArray()).ToUpperInvariant();
        if (c.IsIndividual) { c.Industry = null; c.EmployeeCount = null; }
        else { c.Gender = null; c.BirthDate = null; c.IdNumber = null; }
    }

    /// <summary>Ngày sinh hợp lệ và CCCD không trùng khách hàng khác</summary>
    private async Task<IActionResult?> CheckPersonAsync(Customer c)
    {
        if (c.BirthDate is DateTime b && (b > DateTime.Today || b < new DateTime(1900, 1, 1))) return Error(400, "invalid_birth_date", I18n.T("Ngày sinh không hợp lệ"));
        if (c.IdNumber != null && await Db.Customers.IgnoreQueryFilters().AnyAsync(x => x.Id != c.Id && x.IdNumber == c.IdNumber))
            return Error(409, "duplicate_id_number", I18n.T("Số CCCD / hộ chiếu đã thuộc về khách hàng khác"));
        return null;
    }
}

// ---------------- Người liên hệ ----------------

public class ContactInput
{
    [StringLength(150)] public string? FullName { get; set; }
    [StringLength(100)] public string? JobTitle { get; set; }
    public int? CustomerId { get; set; }
    [EmailAddress, StringLength(150)] public string? Email { get; set; }
    [StringLength(20)] public string? Phone { get; set; }
    public DateTime? BirthDate { get; set; }
    public bool? IsPrimary { get; set; }
    public string? BuyingRole { get; set; }
    public string? Attitude { get; set; }
    [Range(1, 5)] public int? RelationshipStrength { get; set; }
    [StringLength(1000)] public string? Notes { get; set; }
    public int? OwnerId { get; set; }
}

[Route("api/v1/contacts")]
public class ContactsApiController : ApiBase
{
    public ContactsApiController(CrmDbContext db) : base(db) { }

    [HttpGet]
    public async Task<IActionResult> List(int? customerId, string? q, int page = 1, int pageSize = 50)
    {
        if (Need("Customers", PermissionService.View) is { } deny) return deny;
        var query = Db.Contacts.VisibleTo(User, Db).AsNoTracking();
        if (customerId.HasValue) query = query.Where(c => c.CustomerId == customerId);
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(c => c.FullName.Contains(q) || (c.Email != null && c.Email.Contains(q)) || (c.Phone != null && c.Phone.Contains(q)));
        return Ok(await PageAsync(query.OrderBy(c => c.Id), page, pageSize, ApiMapper.Contact));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        if (Need("Customers", PermissionService.View) is { } deny) return deny;
        var c = await Db.Contacts.VisibleTo(User, Db).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return c == null ? NotFoundError() : Ok(ApiMapper.Contact(c));
    }

    [HttpPost]
    public async Task<IActionResult> Create(ContactInput m)
    {
        if (Need("Customers", PermissionService.Create) is { } deny) return deny;
        if (string.IsNullOrWhiteSpace(m.FullName)) return Error(400, "validation_failed", I18n.T("Vui lòng nhập họ tên"));
        if (m.CustomerId.HasValue && !await Db.Customers.VisibleTo(User, Db).AnyAsync(x => x.Id == m.CustomerId)) return Error(400, "invalid_customer", I18n.T("Khách hàng không hợp lệ."));
        var c = new Contact { CreatedAt = DateTime.Now };
        if (await ApplyAsync(m, c) is { } err) return err;
        c.OwnerId = await OwnerAsync(m.OwnerId);
        if (Validate(c) is { } bad) return bad;
        Db.Contacts.Add(c);
        await Db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = c.Id }, ApiMapper.Contact(c));
    }

    [HttpPatch("{id:int}")]
    public async Task<IActionResult> Update(int id, ContactInput m)
    {
        if (Need("Customers", PermissionService.Edit) is { } deny) return deny;
        var c = await Db.Contacts.VisibleTo(User, Db).FirstOrDefaultAsync(x => x.Id == id);
        if (c == null || !User.CanAccess(c)) return NotFoundError();
        if (m.CustomerId.HasValue && m.CustomerId != c.CustomerId && !await Db.Customers.VisibleTo(User, Db).AnyAsync(x => x.Id == m.CustomerId))
            return Error(400, "invalid_customer", I18n.T("Khách hàng không hợp lệ."));
        if (await ApplyAsync(m, c) is { } err) return err;
        if (m.OwnerId.HasValue && User.SeesAll()) c.OwnerId = await OwnerAsync(m.OwnerId);
        if (Validate(c) is { } bad) return bad;
        await Db.SaveChangesAsync();
        return Ok(ApiMapper.Contact(c));
    }

    private async Task<IActionResult?> ApplyAsync(ContactInput m, Contact c)
    {
        if (!string.IsNullOrWhiteSpace(m.FullName)) c.FullName = m.FullName.Trim();
        if (m.JobTitle != null) c.JobTitle = m.JobTitle;
        if (m.CustomerId.HasValue) c.CustomerId = m.CustomerId;
        if (m.Email != null) c.Email = m.Email;
        if (m.Phone != null) c.Phone = m.Phone;
        if (m.BirthDate != null) c.BirthDate = m.BirthDate;
        if (m.IsPrimary != null) c.IsPrimary = m.IsPrimary.Value;
        if (m.Notes != null) c.Notes = m.Notes;
        if (m.BuyingRole != null) c.BuyingRole = TryEnum<BuyingRole>(m.BuyingRole, out var r) ? r : null;
        if (m.Attitude != null) c.Attitude = TryEnum<ContactAttitude>(m.Attitude, out var a) ? a : null;
        if (m.RelationshipStrength != null) c.RelationshipStrength = m.RelationshipStrength;
        if (c.IsPrimary && c.CustomerId.HasValue)
            foreach (var o in await Db.Contacts.Where(x => x.CustomerId == c.CustomerId && x.Id != c.Id && x.IsPrimary).ToListAsync()) o.IsPrimary = false;
        return null;
    }
}

// ---------------- Lead ----------------

public class LeadInput
{
    [StringLength(150)] public string? FullName { get; set; }
    [StringLength(200)] public string? Company { get; set; }
    [StringLength(100)] public string? JobTitle { get; set; }
    [EmailAddress, StringLength(150)] public string? Email { get; set; }
    [StringLength(20)] public string? Phone { get; set; }
    public string? Source { get; set; }
    public string? Status { get; set; }
    public string? Rating { get; set; }
    [Range(0, 1_000_000_000_000)] public decimal? EstimatedValue { get; set; }
    [StringLength(2000)] public string? Description { get; set; }
    public int? CampaignId { get; set; }
    [StringLength(100)] public string? UtmSource { get; set; }
    [StringLength(100)] public string? UtmMedium { get; set; }
    [StringLength(150)] public string? UtmCampaign { get; set; }
    /// <summary>Chủ thể đã đồng ý xử lý dữ liệu (ghi nhận nhật ký đồng ý)</summary>
    public bool? Consent { get; set; }
    /// <summary>Đồng ý nhận email tiếp thị</summary>
    public bool? MarketingConsent { get; set; }
    public int? OwnerId { get; set; }
}

[Route("api/v1/leads")]
public class LeadsApiController : ApiBase
{
    public LeadsApiController(CrmDbContext db) : base(db) { }

    [HttpGet]
    public async Task<IActionResult> List(string? status, string? source, DateTime? createdSince, string? q, int page = 1, int pageSize = 50)
    {
        if (Need("Leads", PermissionService.View) is { } deny) return deny;
        var query = Db.Leads.VisibleTo(User, Db).AsNoTracking();
        if (TryEnum<LeadStatus>(status, out var st)) query = query.Where(l => l.Status == st);
        if (TryEnum<LeadSource>(source, out var so)) query = query.Where(l => l.Source == so);
        if (createdSince.HasValue) query = query.Where(l => l.CreatedAt >= createdSince);
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(l => l.FullName.Contains(q) || (l.Company != null && l.Company.Contains(q)) || (l.Email != null && l.Email.Contains(q)) || (l.Phone != null && l.Phone.Contains(q)));
        return Ok(await PageAsync(query.OrderByDescending(l => l.Id), page, pageSize, ApiMapper.Lead));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        if (Need("Leads", PermissionService.View) is { } deny) return deny;
        var l = await Db.Leads.VisibleTo(User, Db).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return l == null ? NotFoundError() : Ok(ApiMapper.Lead(l));
    }

    [HttpPost]
    public async Task<IActionResult> Create(LeadInput m, [FromServices] ConsentService consent)
    {
        if (Need("Leads", PermissionService.Create) is { } deny) return deny;
        if (string.IsNullOrWhiteSpace(m.FullName)) return Error(400, "validation_failed", I18n.T("Vui lòng nhập họ tên"));
        var l = new Lead { Source = LeadSource.Website, Status = LeadStatus.New, CreatedAt = DateTime.Now };
        Apply(m, l);
        if (m.Consent == true) l.ConsentAt = DateTime.Now;
        l.OwnerId = await OwnerAsync(m.OwnerId);
        if (Validate(l) is { } bad) return bad;
        Db.Leads.Add(l);
        await Db.SaveChangesAsync();
        if (m.Consent == true) consent.Record("Lead", l.Id, l.Email, ConsentPurpose.DataProcessing, true, ConsentSource.Api, I18n.T("Gửi qua API"), UserId, HttpContext.Connection.RemoteIpAddress?.ToString());
        if (m.MarketingConsent.HasValue) consent.Record("Lead", l.Id, l.Email, ConsentPurpose.EmailMarketing, m.MarketingConsent.Value, ConsentSource.Api, I18n.T("Gửi qua API"), UserId, HttpContext.Connection.RemoteIpAddress?.ToString());
        await Db.SaveChangesAsync();
        await LeadScoring.RecalculateAsync(Db, new[] { l.Id });
        return CreatedAtAction(nameof(Get), new { id = l.Id }, ApiMapper.Lead(l));
    }

    [HttpPatch("{id:int}")]
    public async Task<IActionResult> Update(int id, LeadInput m)
    {
        if (Need("Leads", PermissionService.Edit) is { } deny) return deny;
        var l = await Db.Leads.VisibleTo(User, Db).FirstOrDefaultAsync(x => x.Id == id);
        if (l == null || !User.CanAccess(l)) return NotFoundError();
        if (l.Status == LeadStatus.Converted) return Error(409, "converted", I18n.T("Lead đã chuyển đổi, không sửa được."));
        if (TryEnum<LeadStatus>(m.Status, out var st) && st == LeadStatus.Converted)
            return Error(400, "use_convert", I18n.T("Chuyển đổi lead thực hiện trên giao diện CRM (tạo khách hàng, liên hệ, cơ hội)."));
        Apply(m, l);
        if (m.OwnerId.HasValue && User.SeesAll()) l.OwnerId = await OwnerAsync(m.OwnerId);
        if (Validate(l) is { } bad) return bad;
        await Db.SaveChangesAsync();
        await LeadScoring.RecalculateAsync(Db, new[] { l.Id });
        return Ok(ApiMapper.Lead(l));
    }

    private static void Apply(LeadInput m, Lead l)
    {
        if (!string.IsNullOrWhiteSpace(m.FullName)) l.FullName = m.FullName.Trim();
        if (m.Company != null) l.Company = m.Company;
        if (m.JobTitle != null) l.JobTitle = m.JobTitle;
        if (m.Email != null) l.Email = m.Email;
        if (m.Phone != null) l.Phone = m.Phone;
        if (TryEnum<LeadSource>(m.Source, out var so)) l.Source = so;
        if (TryEnum<LeadStatus>(m.Status, out var st) && st != LeadStatus.Converted) l.Status = st;
        if (TryEnum<LeadRating>(m.Rating, out var ra)) l.Rating = ra;
        if (m.EstimatedValue.HasValue) l.EstimatedValue = m.EstimatedValue.Value;
        if (m.Description != null) l.Description = m.Description;
        if (m.CampaignId.HasValue) l.CampaignId = m.CampaignId;
        if (m.UtmSource != null) l.UtmSource = m.UtmSource;
        if (m.UtmMedium != null) l.UtmMedium = m.UtmMedium;
        if (m.UtmCampaign != null) l.UtmCampaign = m.UtmCampaign;
    }
}

// ---------------- Cơ hội ----------------

public class OpportunityInput
{
    [StringLength(200)] public string? Name { get; set; }
    public int? CustomerId { get; set; }
    public int? ContactId { get; set; }
    public string? Stage { get; set; }
    [Range(0, 1_000_000_000_000)] public decimal? Amount { get; set; }
    public DateTime? ExpectedCloseDate { get; set; }
    public string? Source { get; set; }
    [StringLength(500)] public string? LostReason { get; set; }
    [StringLength(2000)] public string? Description { get; set; }
    public int? OwnerId { get; set; }
}

[Route("api/v1/opportunities")]
public class OpportunitiesApiController : ApiBase
{
    public OpportunitiesApiController(CrmDbContext db) : base(db) { }

    [HttpGet]
    public async Task<IActionResult> List(string? stage, int? customerId, bool? open, int page = 1, int pageSize = 50)
    {
        if (Need("Opportunities", PermissionService.View) is { } deny) return deny;
        var query = Db.Opportunities.VisibleTo(User, Db).AsNoTracking();
        if (TryEnum<OpportunityStage>(stage, out var s)) query = query.Where(o => o.Stage == s);
        if (customerId.HasValue) query = query.Where(o => o.CustomerId == customerId);
        if (open == true) query = query.Where(o => o.Stage != OpportunityStage.ClosedWon && o.Stage != OpportunityStage.ClosedLost);
        return Ok(await PageAsync(query.OrderByDescending(o => o.Id), page, pageSize, ApiMapper.Opportunity));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        if (Need("Opportunities", PermissionService.View) is { } deny) return deny;
        var o = await Db.Opportunities.VisibleTo(User, Db).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return o == null ? NotFoundError() : Ok(ApiMapper.Opportunity(o));
    }

    [HttpPost]
    public async Task<IActionResult> Create(OpportunityInput m)
    {
        if (Need("Opportunities", PermissionService.Create) is { } deny) return deny;
        if (string.IsNullOrWhiteSpace(m.Name)) return Error(400, "validation_failed", I18n.T("Vui lòng nhập tên cơ hội"));
        if (m.CustomerId == null || !await Db.Customers.VisibleTo(User, Db).AnyAsync(x => x.Id == m.CustomerId)) return Error(400, "invalid_customer", I18n.T("Khách hàng không hợp lệ."));
        var o = new Opportunity { CreatedAt = DateTime.Now, Stage = OpportunityStage.Prospecting, Probability = (int)OpportunityStage.Prospecting };
        if (await ApplyAsync(m, o) is { } err) return err;
        o.OwnerId = await OwnerAsync(m.OwnerId);
        if (Validate(o) is { } bad) return bad;
        Db.Opportunities.Add(o);
        await Db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = o.Id }, ApiMapper.Opportunity(o));
    }

    [HttpPatch("{id:int}")]
    public async Task<IActionResult> Update(int id, OpportunityInput m)
    {
        if (Need("Opportunities", PermissionService.Edit) is { } deny) return deny;
        var o = await Db.Opportunities.VisibleTo(User, Db).FirstOrDefaultAsync(x => x.Id == id);
        if (o == null || !User.CanAccess(o)) return NotFoundError();
        if (m.CustomerId.HasValue && m.CustomerId != o.CustomerId && !await Db.Customers.VisibleTo(User, Db).AnyAsync(x => x.Id == m.CustomerId))
            return Error(400, "invalid_customer", I18n.T("Khách hàng không hợp lệ."));
        if (await ApplyAsync(m, o) is { } err) return err;
        if (m.OwnerId.HasValue && User.SeesAll()) o.OwnerId = await OwnerAsync(m.OwnerId);
        if (Validate(o) is { } bad) return bad;
        await Db.SaveChangesAsync();
        return Ok(ApiMapper.Opportunity(o));
    }

    private async Task<IActionResult?> ApplyAsync(OpportunityInput m, Opportunity o)
    {
        if (!string.IsNullOrWhiteSpace(m.Name)) o.Name = m.Name.Trim();
        if (m.CustomerId.HasValue) o.CustomerId = m.CustomerId;
        if (m.ContactId.HasValue)
        {
            if (!await Db.Contacts.AnyAsync(c => c.Id == m.ContactId && c.CustomerId == o.CustomerId)) return Error(400, "invalid_contact", I18n.T("Người liên hệ không thuộc khách hàng."));
            o.ContactId = m.ContactId;
        }
        if (m.Amount.HasValue) o.Amount = m.Amount.Value;
        if (m.ExpectedCloseDate.HasValue) o.ExpectedCloseDate = m.ExpectedCloseDate;
        if (TryEnum<LeadSource>(m.Source, out var so)) o.Source = so;
        if (m.Description != null) o.Description = m.Description;
        if (m.Stage != null)
        {
            if (!TryEnum<OpportunityStage>(m.Stage, out var st)) return Error(400, "invalid_stage", I18n.T("Giai đoạn không hợp lệ."));
            if (st == OpportunityStage.ClosedLost && string.IsNullOrWhiteSpace(m.LostReason ?? o.LostReason)) return Error(400, "lost_reason_required", I18n.T("Vui lòng nhập lý do thua."));
            o.Stage = st; o.Probability = (int)st;
            if (o.IsClosed)
            {
                o.ClosedAt ??= DateTime.Now;
                if (st == OpportunityStage.ClosedLost) o.LostReason = m.LostReason ?? o.LostReason;
                if (st == OpportunityStage.ClosedWon && o.CustomerId.HasValue && await Db.Customers.FindAsync(o.CustomerId) is { Type: CustomerType.Prospect } c) c.Type = CustomerType.Customer;
            }
            else { o.ClosedAt = null; o.LostReason = null; }
        }
        return null;
    }
}

// ---------------- Dữ liệu chỉ đọc: sản phẩm, hợp đồng, hoá đơn, phiếu thu ----------------

[Route("api/v1")]
public class FinanceApiController : ApiBase
{
    public FinanceApiController(CrmDbContext db) : base(db) { }

    [HttpGet("products")]
    public async Task<IActionResult> Products(string? q, int page = 1, int pageSize = 100)
    {
        if (Need("Products", PermissionService.View) is { } deny) return deny;
        var query = Db.Products.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(p => p.Name.Contains(q) || p.Code.Contains(q));
        return Ok(await PageAsync(query.OrderBy(p => p.Code), page, pageSize, ApiMapper.Product));
    }

    [HttpGet("contracts")]
    public async Task<IActionResult> Contracts(int? customerId, string? status, int page = 1, int pageSize = 50)
    {
        if (Need("Contracts", PermissionService.View) is { } deny) return deny;
        var query = Db.Contracts.VisibleTo(User, Db).AsNoTracking();
        if (customerId.HasValue) query = query.Where(c => c.CustomerId == customerId);
        if (TryEnum<ContractStatus>(status, out var s)) query = query.Where(c => c.Status == s);
        return Ok(await PageAsync(query.OrderByDescending(c => c.Id), page, pageSize, c => ApiMapper.Contract(c)));
    }

    [HttpGet("contracts/{id:int}")]
    public async Task<IActionResult> Contract(int id)
    {
        if (Need("Contracts", PermissionService.View) is { } deny) return deny;
        var c = await Db.Contracts.VisibleTo(User, Db).Include(x => x.Lines).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return c == null ? NotFoundError() : Ok(ApiMapper.Contract(c, true));
    }

    [HttpGet("invoices")]
    public async Task<IActionResult> Invoices(int? customerId, string? status, DateTime? from, int page = 1, int pageSize = 50)
    {
        if (Need("Invoices", PermissionService.View) is { } deny) return deny;
        var query = Db.Invoices.VisibleTo(User, Db).AsNoTracking();
        if (customerId.HasValue) query = query.Where(i => i.CustomerId == customerId);
        if (TryEnum<InvoiceStatus>(status, out var s)) query = query.Where(i => i.Status == s);
        if (from.HasValue) query = query.Where(i => i.InvoiceDate >= from);
        return Ok(await PageAsync(query.OrderByDescending(i => i.Id), page, pageSize, i => ApiMapper.Invoice(i)));
    }

    [HttpGet("invoices/{id:int}")]
    public async Task<IActionResult> Invoice(int id)
    {
        if (Need("Invoices", PermissionService.View) is { } deny) return deny;
        var i = await Db.Invoices.VisibleTo(User, Db).Include(x => x.Lines).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return i == null ? NotFoundError() : Ok(ApiMapper.Invoice(i, true));
    }

    [HttpGet("payments")]
    public async Task<IActionResult> Payments(int? customerId, DateTime? from, int page = 1, int pageSize = 50)
    {
        if (Need("Payments", PermissionService.View) is { } deny) return deny;
        var query = Db.Payments.VisibleTo(User, Db).AsNoTracking();
        if (customerId.HasValue) query = query.Where(p => p.CustomerId == customerId);
        if (from.HasValue) query = query.Where(p => p.PaymentDate >= from);
        return Ok(await PageAsync(query.OrderByDescending(p => p.Id), page, pageSize, ApiMapper.Payment));
    }

    [HttpGet("payments/{id:int}")]
    public async Task<IActionResult> Payment(int id)
    {
        if (Need("Payments", PermissionService.View) is { } deny) return deny;
        var p = await Db.Payments.VisibleTo(User, Db).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return p == null ? NotFoundError() : Ok(ApiMapper.Payment(p));
    }
}

// ---------------- Phiếu hỗ trợ ----------------

public class TicketInput
{
    [StringLength(200)] public string? Subject { get; set; }
    [StringLength(4000)] public string? Description { get; set; }
    public int? CustomerId { get; set; }
    public int? ContactId { get; set; }
    public string? Priority { get; set; }
    public string? Channel { get; set; }
    [StringLength(100)] public string? Category { get; set; }
    [EmailAddress, StringLength(150)] public string? ReporterEmail { get; set; }
}

[Route("api/v1/tickets")]
public class TicketsApiController : ApiBase
{
    public TicketsApiController(CrmDbContext db) : base(db) { }

    [HttpGet]
    public async Task<IActionResult> List(int? customerId, string? status, int page = 1, int pageSize = 50)
    {
        if (Need("Tickets", PermissionService.View) is { } deny) return deny;
        var query = Db.Tickets.VisibleTo(User, Db).AsNoTracking();
        if (customerId.HasValue) query = query.Where(t => t.CustomerId == customerId);
        if (TryEnum<TicketStatus>(status, out var s)) query = query.Where(t => t.Status == s);
        return Ok(await PageAsync(query.OrderByDescending(t => t.Id), page, pageSize, ApiMapper.Ticket));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        if (Need("Tickets", PermissionService.View) is { } deny) return deny;
        var t = await Db.Tickets.VisibleTo(User, Db).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return t == null ? NotFoundError() : Ok(ApiMapper.Ticket(t));
    }

    [HttpPost]
    public async Task<IActionResult> Create(TicketInput m)
    {
        if (Need("Tickets", PermissionService.Create) is { } deny) return deny;
        if (string.IsNullOrWhiteSpace(m.Subject)) return Error(400, "validation_failed", I18n.T("Vui lòng nhập tiêu đề"));
        if (m.CustomerId == null || !await Db.Customers.VisibleTo(User, Db).AnyAsync(c => c.Id == m.CustomerId)) return Error(400, "invalid_customer", I18n.T("Khách hàng không hợp lệ."));
        var prefix = $"YC-{DateTime.Today:yyyy}-";
        var n = await Db.Tickets.IgnoreQueryFilters().CountAsync(x => x.Number.StartsWith(prefix)) + 1;
        string no;
        do no = $"{prefix}{n++:0000}"; while (await Db.Tickets.IgnoreQueryFilters().AnyAsync(x => x.Number == no));
        var t = new Ticket
        {
            Number = no, Subject = m.Subject.Trim(), Description = m.Description, CustomerId = m.CustomerId, Category = m.Category, ReporterEmail = m.ReporterEmail,
            ContactId = m.ContactId.HasValue && await Db.Contacts.AnyAsync(c => c.Id == m.ContactId && c.CustomerId == m.CustomerId) ? m.ContactId : null,
            Priority = TryEnum<TicketPriority>(m.Priority, out var p) ? p : TicketPriority.Normal,
            Channel = TryEnum<TicketChannel>(m.Channel, out var ch) ? ch : TicketChannel.Web,
            Status = TicketStatus.New, CreatedById = UserId, CreatedAt = DateTime.Now
        };
        t.ApplySla();
        t.Comments.Add(new TicketComment { Body = I18n.T("Tiếp nhận yêu cầu qua API."), IsSystem = true, IsInternal = true, AuthorId = UserId, CreatedAt = DateTime.Now });
        if (Validate(t) is { } bad) return bad;
        Db.Tickets.Add(t);
        await Db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = t.Id }, ApiMapper.Ticket(t));
    }
}

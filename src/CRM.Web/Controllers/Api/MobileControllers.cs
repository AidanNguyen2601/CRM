using System.ComponentModel.DataAnnotations;
using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers.Api;

// API riêng cho ứng dụng di động. Danh sách / thêm / sửa khách hàng, liên hệ, lead, cơ hội dùng chung /api/v1.

public record MobileLoginInput([Required] string Username, [Required] string Password, string? Code);
public record MobileActivityInput(string? Type, [Required, StringLength(200)] string Subject, DateTime? DueDate, string? Description,
    int? CustomerId, int? LeadId, int? OpportunityId, bool Done);
public record MobileResultInput(string? Result);
public record MobileCommentInput([Required, StringLength(4000)] string Body, bool IsInternal);
public record MobileTicketActionInput(string Action, string? Resolution);
public record MobileDecisionInput(bool Approve, string? Note);
public record MobileAssetVisitInput(string? Kind, [StringLength(1000)] string? Notes, decimal? Cost, DateTime? Date);
public record MobileDeliveredInput([StringLength(100)] string? ReceivedBy, [StringLength(300)] string? Note, MobileReceiptInput? Photo);
public record MobileContactInput(string? Type, [StringLength(2000)] string? Note);
public record MobileReceiptInput([StringLength(200)] string FileName, string Base64);
public record MobileExpenseInput(string? Category, decimal Amount, DateTime? Date, [Required, StringLength(500)] string Description, int? CustomerId, bool Submit, MobileReceiptInput? Receipt);
public record MobileTicketInput(int CustomerId, [Required, StringLength(200)] string Subject, [StringLength(4000)] string? Description, string? Priority);

/// <summary>Đăng nhập: cùng quy tắc với web (khoá tạm khi sai nhiều lần, xác thực 2 lớp, nhật ký đăng nhập)</summary>
[ApiController]
[AllowAnonymous]
[Route("api/mobile/v1/auth")]
[EnableRateLimiting(ApiBase.RatePolicy)]
public class MobileAuthController : ControllerBase
{
    private readonly CrmDbContext _db;
    public MobileAuthController(CrmDbContext db) => _db = db;

    [HttpPost("login")]
    public async Task<IActionResult> Login(MobileLoginInput m,
        [FromServices] IPasswordHasher<AppUser> hasher, [FromServices] MobileTokens tokens, [FromServices] SettingsStore settings,
        [FromServices] NotificationService notify, [FromServices] Microsoft.AspNetCore.DataProtection.IDataProtectionProvider dp)
    {
        var policy = await settings.GetAsync<SecuritySettings>(SecuritySettings.Key);
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Username == m.Username);
        var generic = I18n.T("Tên đăng nhập hoặc mật khẩu không đúng, hoặc tài khoản đã bị khóa.");

        if (user == null || !user.IsActive) return await Fail(user?.Id, m.Username, "Tài khoản không tồn tại hoặc ngưng hoạt động", "invalid_login", generic);
        if (user.LockoutUntil > DateTime.Now)
            return await Fail(user.Id, m.Username, "Đang bị khóa tạm", "locked",
                I18n.T("Tài khoản đang tạm khóa đến {0} do đăng nhập sai nhiều lần. Vui lòng thử lại sau hoặc liên hệ quản trị.", user.LockoutUntil.Value.ToString("HH:mm dd/MM")));
        if (hasher.VerifyHashedPassword(user, user.PasswordHash, m.Password) == PasswordVerificationResult.Failed)
        {
            await RegisterFailureAsync(user, policy, notify);
            return await Fail(user.Id, m.Username, "Sai mật khẩu", "invalid_login", generic);
        }
        if (user.TwoFactorEnabled && !string.IsNullOrEmpty(user.TwoFactorSecret))
        {
            if (string.IsNullOrWhiteSpace(m.Code)) return Unauthorized(new { error = "two_factor_required", message = I18n.T("Nhập mã xác thực 2 lớp.") });
            if (!Totp.Verify(AccountController.UnprotectSecret(dp, user.TwoFactorSecret), m.Code))
            {
                await RegisterFailureAsync(user, policy, notify);
                return await Fail(user.Id, m.Username, "Sai mã xác thực 2 lớp", "invalid_code", I18n.T("Mã xác thực không đúng hoặc đã hết hạn."));
            }
        }
        else if (policy.RequireTwoFactorRoles.Contains(user.Role))
            return await Fail(user.Id, m.Username, "Chưa thiết lập 2 lớp", "setup_required", I18n.T("Vui lòng thiết lập xác thực 2 lớp trên bản web trước."));
        if (policy.PasswordExpiryDays > 0 && (user.PasswordChangedAt ?? user.CreatedAt) < DateTime.Now.AddDays(-policy.PasswordExpiryDays))
            return await Fail(user.Id, m.Username, "Mật khẩu hết hạn", "password_expired", I18n.T("Mật khẩu đã hết hạn, vui lòng đổi trên bản web."));

        user.FailedLoginCount = 0; user.LockoutUntil = null; user.LastLoginAt = DateTime.Now;
        Log(user.Id, user.Username, true, "Đăng nhập (ứng dụng di động)");
        await _db.SaveChangesAsync();
        return Ok(new { token = tokens.Issue(user), expiresAt = DateTime.Now.Add(MobileTokens.Lifetime) });
    }

    private async Task<IActionResult> Fail(int? userId, string username, string reason, string code, string message)
    {
        Log(userId, username, false, reason);
        await _db.SaveChangesAsync();
        return Unauthorized(new { error = code, message });
    }

    private async Task RegisterFailureAsync(AppUser user, SecuritySettings policy, NotificationService notify)
    {
        user.FailedLoginCount++;
        if (policy.MaxFailedAttempts > 0 && user.FailedLoginCount >= policy.MaxFailedAttempts)
        {
            user.LockoutUntil = DateTime.Now.AddMinutes(Math.Max(1, policy.LockoutMinutes));
            user.FailedLoginCount = 0;
            foreach (var adminId in await _db.Users.Where(u => u.IsActive && u.Role == AppRoles.Admin).Select(u => u.Id).ToListAsync())
                notify.Add(adminId, "security", I18n.T("Tài khoản {0} bị tạm khóa do đăng nhập sai nhiều lần", user.Username), "/Audit/Logins?FailedOnly=true",
                    body: I18n.T("IP: {0}", HttpContext.Connection.RemoteIpAddress?.ToString() ?? "?"));
        }
        await _db.SaveChangesAsync();
    }

    private void Log(int? userId, string username, bool success, string reason)
    {
        var ua = Request.Headers.UserAgent.ToString();
        _db.LoginLogs.Add(new LoginLog
        {
            UserId = userId, Username = username.Length > 50 ? username[..50] : username, Success = success, Reason = reason,
            Ip = HttpContext.Connection.RemoteIpAddress?.ToString(), UserAgent = ua.Length > 300 ? ua[..300] : ua, At = DateTime.Now
        });
    }
}

[Route("api/mobile/v1")]
public class MobileAppController : ApiBase
{
    private readonly PermissionService _perms;
    public MobileAppController(CrmDbContext db, PermissionService perms) : base(db) => _perms = perms;

    private bool Can(string module, string op) => _perms.Can(User, module + "." + op);

    // ---------- Người dùng + trang chủ ----------

    [HttpGet("me")]
    public IActionResult Me()
    {
        var modules = new[] { "Customers", "Leads", "Opportunities", "Quotes", "Invoices", "Activities", "Tickets", "Kpi", "Approvals", "Complaints", "Assets", "Expenses", "Orders", "Inventory" };
        return Ok(new
        {
            id = UserId, username = User.Identity!.Name, fullName = User.GetFullName(),
            role = User.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value, isManager = User.SeesAll(),
            permissions = modules.SelectMany(m => new[] { "View", "Create", "Edit" }.Select(op => (m, op)))
                .Where(x => Can(x.m, x.op == "View" ? PermissionService.View : x.op == "Create" ? PermissionService.Create : PermissionService.Edit))
                .Select(x => $"{x.m}.{x.op}")
        });
    }

    [HttpGet("home")]
    public async Task<IActionResult> Home([FromServices] KpiService kpi)
    {
        var now = DateTime.Now;
        var today = DateTime.Today;
        var monthStart = new DateTime(today.Year, today.Month, 1);
        var acts = Db.Activities.VisibleTo(User).Where(a => a.Status == ActivityStatus.Planned);
        var opps = Db.Opportunities.VisibleTo(User).Where(o => o.Stage != OpportunityStage.ClosedWon && o.Stage != OpportunityStage.ClosedLost);
        var tickets = Db.Tickets.VisibleTickets(User).Where(t => t.Status == TicketStatus.New || t.Status == TicketStatus.InProgress || t.Status == TicketStatus.WaitingCustomer);

        object? myKpi = null;
        if (Can("Kpi", PermissionService.View))
        {
            var users = await kpi.SalesUsersAsync();
            if (!User.SeesAll()) users = users.Where(u => u.Id == UserId).ToList();
            if (users.Count > 0)
                myKpi = Metrics(KpiService.Total(await kpi.ComputeAsync(KpiPeriod.Month(today.Year, today.Month), users), new AppUser()));
        }

        return Ok(new
        {
            overdueActivities = await acts.CountAsync(a => a.DueDate < now),
            todayActivities = await acts.CountAsync(a => a.DueDate >= today && a.DueDate < today.AddDays(1)),
            unreadNotifications = await Db.Notifications.CountAsync(n => n.UserId == UserId && !n.IsRead),
            openTickets = Can("Tickets", PermissionService.View) ? await tickets.CountAsync() : 0,
            breachedTickets = Can("Tickets", PermissionService.View) ? await tickets.CountAsync(t => t.ResolveDueAt < now || (t.FirstResponseAt == null && t.ResponseDueAt < now)) : 0,
            openPipeline = Can("Opportunities", PermissionService.View) ? await opps.SumAsync(o => (decimal?)o.Amount) ?? 0 : 0,
            openOpportunities = Can("Opportunities", PermissionService.View) ? await opps.CountAsync() : 0,
            wonThisMonth = Can("Opportunities", PermissionService.View)
                ? await Db.Opportunities.VisibleTo(User).Where(o => o.Stage == OpportunityStage.ClosedWon && o.ClosedAt >= monthStart).SumAsync(o => (decimal?)o.Amount) ?? 0 : 0,
            kpi = myKpi,
            // Việc chờ duyệt (đề nghị nhiều cấp + chiết khấu báo giá) và việc gấp (khiếu nại quá hạn / sắp hạn, bảo trì đến hạn)
            pendingApprovals = await PendingApprovalCountAsync(),
            urgent = await UrgentCountAsync(),
            // Khách quá hạn chăm sóc của tôi (app mới cộng vào nút Việc gấp; app cũ không biết trường này)
            careOverdue = Can("Customers", PermissionService.View) ? (await MyOverdueCareAsync()).Count : 0,
            // Phiếu giao cần giao (chờ xuất kho / đang giao)
            deliveries = Can("Orders", PermissionService.View)
                ? await Db.Deliveries.CountAsync(d => Db.SalesOrders.VisibleTo(User).Select(o => o.Id).Contains(d.SalesOrderId) && (d.Status == DeliveryStatus.Draft || d.Status == DeliveryStatus.Shipped)) : 0
        });
    }

    private async Task<int> PendingApprovalCountAsync()
    {
        var n = Can("Approvals", PermissionService.View) ? (await HttpContext.RequestServices.GetRequiredService<ApprovalService>().PendingForAsync(User, UserId)).Count : 0;
        if (User.SeesAll() && Can("Quotes", PermissionService.View))
        {
            var policy = await HttpContext.RequestServices.GetRequiredService<PricingService>().PolicyAsync();
            n += (await Db.Quotes.AsNoTracking().Where(q => q.ApprovalStatus == QuoteApproval.Pending).ToListAsync()).Count(q => CanDecide(policy, q));
        }
        return n;
    }

    private async Task<int> UrgentCountAsync()
    {
        var soon = DateTime.Today.AddDays(2);
        var n = 0;
        if (Can("Complaints", PermissionService.View)) n += await VisibleComplaints().CountAsync(c => (c.Status == ComplaintStatus.New || c.Status == ComplaintStatus.InProgress) && c.DueDate <= soon);
        if (Can("Assets", PermissionService.View)) n += await VisibleAssets().CountAsync(a => !a.IsRetired && a.NextMaintenanceDate != null && a.NextMaintenanceDate <= DateTime.Today.AddDays(AssetCareService.MaintenanceLeadDays));
        if (User.SeesAll()) n += await Db.Refunds.CountAsync(r => r.Status == RefundStatus.Approved);
        return n;
    }

    /// <summary>Cùng quy tắc với web: CSKH / quản lý thấy mọi khiếu nại, nhân viên khác thấy khiếu nại của khách mình phụ trách</summary>
    private IQueryable<Complaint> VisibleComplaints()
    {
        if (User.IsSupportDesk() || User.SeesAll()) return Db.Complaints;
        var ids = Db.Customers.VisibleTo(User, Db).Select(c => c.Id);
        return Db.Complaints.Where(c => ids.Contains(c.CustomerId) || c.OwnerId == UserId);
    }

    private IQueryable<CustomerAsset> VisibleAssets()
    {
        var ids = Db.Customers.VisibleTo(User, Db).Select(c => c.Id);
        return Db.CustomerAssets.Where(a => ids.Contains(a.CustomerId));
    }

    // ---------- Duyệt nhiều cấp (hợp đồng, vượt hạn mức, hoàn tiền) ----------

    [HttpGet("approvals/requests")]
    public async Task<IActionResult> ApprovalRequests([FromServices] ApprovalService approvals)
    {
        if (Need("Approvals", PermissionService.View) is { } deny) return deny;
        var list = await approvals.PendingForAsync(User, UserId);
        return Ok(new
        {
            data = list.Select(r => new
            {
                r.Id, kind = r.Kind.ToString(), kindLabel = r.Kind.GetDisplayName(), r.Title, r.Amount, requester = r.RequestedBy?.FullName, r.RequestedAt, r.Reason,
                level = r.CurrentLevel, levels = r.Steps.Count,
                steps = r.Steps.OrderBy(s => s.Level).Select(s => new { s.Level, label = s.Label == null ? null : I18n.T(s.Label), status = s.Status.ToString(), s.Comment })
            })
        });
    }

    [HttpPost("approvals/requests/{id:int}")]
    public async Task<IActionResult> DecideRequest(int id, MobileDecisionInput m, [FromServices] ApprovalService approvals)
    {
        if (Need("Approvals", PermissionService.Edit) is { } deny) return deny;
        var error = await approvals.DecideAsync(id, m.Approve, m.Note, User, UserId);
        return error == null ? Ok(new { ok = true }) : Error(400, "cannot_decide", error);
    }

    // ---------- Việc gấp ----------

    [HttpGet("urgent")]
    public async Task<IActionResult> Urgent()
    {
        var today = DateTime.Today;
        var soon = today.AddDays(2);
        var complaints = Can("Complaints", PermissionService.View)
            ? await VisibleComplaints().AsNoTracking().Where(c => (c.Status == ComplaintStatus.New || c.Status == ComplaintStatus.InProgress) && c.DueDate <= soon)
                .OrderBy(c => c.DueDate).Take(50)
                .Select(c => new { c.Id, c.Number, c.Subject, customer = c.Customer!.Name, c.DueDate, severity = c.Severity.ToString(), status = c.Status.ToString(), overdue = c.DueDate < today })
                .ToListAsync()
            : new();
        var maintenance = Can("Assets", PermissionService.View)
            ? await VisibleAssets().AsNoTracking().Where(a => !a.IsRetired && a.NextMaintenanceDate != null && a.NextMaintenanceDate <= today.AddDays(AssetCareService.MaintenanceLeadDays))
                .OrderBy(a => a.NextMaintenanceDate).Take(50)
                .Select(a => new { a.Id, a.Name, a.SerialNumber, customer = a.Customer!.Name, a.Location, nextDate = a.NextMaintenanceDate, overdue = a.NextMaintenanceDate < today })
                .ToListAsync()
            : new();
        var refunds = User.SeesAll()
            ? await Db.Refunds.AsNoTracking().Where(r => r.Status == RefundStatus.Approved).OrderBy(r => r.Id).Take(50)
                .Select(r => new { r.Id, r.Number, customer = r.Customer!.Name, r.Amount, r.ComplaintId }).ToListAsync()
            : new();
        var care = Can("Customers", PermissionService.View)
            ? (await MyOverdueCareAsync()).Take(50).Select(r => new { r.CustomerId, r.Name, due = r.Due, daysOverdue = r.DaysOverdue(today), lastContact = r.LastContact, r.Interval }).ToList<object>()
            : new List<object>();
        return Ok(new { complaints, maintenance, refunds, care });
    }

    /// <summary>Khách của chính người dùng đã quá hạn chăm sóc định kỳ</summary>
    private async Task<List<CareRow>> MyOverdueCareAsync()
    {
        var today = DateTime.Today;
        var rows = await HttpContext.RequestServices.GetRequiredService<CareService>().ComputeAsync(Db.Customers.VisibleTo(User, Db).Where(c => c.OwnerId == UserId));
        return rows.Where(r => r.Due < today).OrderBy(r => r.Due).ToList();
    }

    /// <summary>Ghi nhận đã liên hệ khách (chăm sóc định kỳ)</summary>
    [HttpPost("care/{customerId:int}/contact")]
    public async Task<IActionResult> CareContact(int customerId, MobileContactInput m, [FromServices] CareService care)
    {
        if (Need("Customers", PermissionService.View) is { } deny) return deny;
        if (!await Db.Customers.VisibleTo(User, Db).AnyAsync(c => c.Id == customerId)) return NotFoundError();
        var type = TryEnum<ActivityType>(m.Type, out var t) && t != ActivityType.Task ? t : ActivityType.Call;
        await care.LogContactAsync(customerId, type, m.Note, UserId);
        return Ok(new { ok = true });
    }

    // ---------- Tồn kho & giao hàng ----------

    /// <summary>Tra tồn kho hàng hoá: tồn, đang giữ cho đơn, khả dụng, theo từng kho</summary>
    [HttpGet("stock")]
    public async Task<IActionResult> Stock(string? q, [FromServices] InventoryService stock)
    {
        if (!Can("Inventory", PermissionService.View) && !Can("Products", PermissionService.View)) return Need("Inventory", PermissionService.View)!;
        var rows = (await stock.RowsAsync(null, q, false)).Take(50).ToList();
        var ids = rows.Select(r => r.ProductId).ToList();
        var on = await stock.OnHandAsync(ids);
        var wh = await Db.Warehouses.AsNoTracking().ToDictionaryAsync(w => w.Id, w => w.Name);
        return Ok(new
        {
            data = rows.Select(r => new
            {
                r.ProductId, r.Code, r.Name, r.Unit, r.OnHand, r.Reserved, r.Available, r.MinStock, low = r.IsLow || r.Available < 0,
                warehouses = on.Where(x => x.Key.Product == r.ProductId && x.Value != 0).Select(x => new { name = wh.GetValueOrDefault(x.Key.Warehouse), qty = x.Value })
            })
        });
    }

    /// <summary>Phiếu giao cần giao (chờ xuất kho / đang giao) của các đơn người dùng được xem</summary>
    [HttpGet("deliveries")]
    public async Task<IActionResult> Deliveries()
    {
        if (Need("Orders", PermissionService.View) is { } deny) return deny;
        var orders = Db.SalesOrders.VisibleTo(User).Select(o => o.Id);
        var list = await Db.Deliveries.AsNoTracking().Where(d => orders.Contains(d.SalesOrderId) && (d.Status == DeliveryStatus.Draft || d.Status == DeliveryStatus.Shipped))
            .OrderBy(d => d.PlannedDate).ThenBy(d => d.Id).Take(50)
            .Select(d => new
            {
                d.Id, d.Number, order = d.SalesOrder!.Number, customer = d.SalesOrder.Customer!.Name, address = d.SalesOrder.ShippingAddress,
                receiver = d.SalesOrder.ReceiverName, phone = d.SalesOrder.ReceiverPhone, warehouse = d.Warehouse!.Name, plannedDate = d.PlannedDate, status = d.Status.ToString(),
                lines = d.Lines.Select(l => new { l.SalesOrderLine!.Description, l.SalesOrderLine.Unit, l.Quantity })
            }).ToListAsync();
        return Ok(new { data = list });
    }

    /// <summary>Ghi khách đã nhận hàng (phiếu chưa xuất kho thì xuất kho luôn), kèm ảnh biên bản ký nhận</summary>
    [HttpPost("deliveries/{id:int}/delivered")]
    [RequestSizeLimit(8_000_000)]
    public async Task<IActionResult> Delivered(int id, MobileDeliveredInput m, [FromServices] SalesOrderService svc, [FromServices] AttachmentService files)
    {
        if (Need("Orders", PermissionService.Edit) is { } deny) return deny;
        var orders = Db.SalesOrders.VisibleTo(User).Select(o => o.Id);
        var d = await Db.Deliveries.FirstOrDefaultAsync(x => x.Id == id && orders.Contains(x.SalesOrderId));
        if (d == null) return NotFoundError();
        byte[]? photo = null;
        if (m.Photo != null)
        {
            try { photo = Convert.FromBase64String(m.Photo.Base64); } catch (FormatException) { return Error(400, "bad_photo", I18n.T("Ảnh không hợp lệ.")); }
            var isJpeg = photo.Length > 3 && photo[0] == 0xFF && photo[1] == 0xD8;
            var isPng = photo.Length > 3 && photo[0] == 0x89 && photo[1] == 0x50;
            if (photo.Length > 5_000_000 || !(isJpeg || isPng)) return Error(400, "bad_photo", I18n.T("Ảnh phải là JPEG / PNG, tối đa 5 MB."));
        }
        var err = await svc.MarkDeliveredAsync(d, m.ReceivedBy, DateTime.Now, m.Note, UserId);
        if (err != null) return Error(409, "invalid_state", err);
        if (photo != null)
        {
            var name = Path.GetFileName(m.Photo!.FileName);
            await files.SaveBytesAsync(AttachmentTarget.Delivery, d.Id, string.IsNullOrWhiteSpace(name) ? $"giao-hang-{d.Number}.jpg" : name, photo, I18n.T("Ảnh ký nhận chụp từ ứng dụng"), UserId);
            await Db.SaveChangesAsync();
        }
        return Ok(new { ok = true, d.Id, status = d.Status.ToString() });
    }

    // ---------- Chi phí bán hàng ----------

    [HttpGet("expenses")]
    public async Task<IActionResult> Expenses()
    {
        if (Need("Expenses", PermissionService.View) is { } deny) return deny;
        return Ok(new
        {
            data = await Db.Expenses.AsNoTracking().Where(e => e.OwnerId == UserId).OrderByDescending(e => e.ExpenseDate).ThenByDescending(e => e.Id).Take(50)
                .Select(e => new { e.Id, e.Number, date = e.ExpenseDate, category = e.Category.ToString(), e.Amount, e.Description, customer = e.Customer!.Name, status = e.Status.ToString(), e.RejectReason })
                .ToListAsync()
        });
    }

    [HttpGet("expense-customers")]
    public async Task<IActionResult> ExpenseCustomers(string q)
    {
        if (Need("Expenses", PermissionService.Create) is { } deny) return deny;
        q = (q ?? "").Trim();
        return Ok(new { data = await Db.Customers.VisibleTo(User, Db).Where(c => c.AnonymizedAt == null && (c.Name.Contains(q) || c.Code.Contains(q))).OrderBy(c => c.Name).Take(20).Select(c => new { c.Id, c.Name }).ToListAsync() });
    }

    /// <summary>Khai chi phí (kèm ảnh hoá đơn base64 JPEG / PNG, tối đa 5 MB), có thể gửi duyệt luôn</summary>
    [HttpPost("expenses")]
    [RequestSizeLimit(8_000_000)]
    public async Task<IActionResult> CreateExpense(MobileExpenseInput m, [FromServices] ExpenseService svc, [FromServices] AttachmentService files)
    {
        if (Need("Expenses", PermissionService.Create) is { } deny) return deny;
        if (m.Amount < 1000) return Error(400, "bad_amount", I18n.T("Số tiền từ 1.000 đ"));
        var day = (m.Date ?? DateTime.Today).Date;
        if (day > DateTime.Today) return Error(400, "bad_date", I18n.T("Ngày chi không được ở tương lai."));
        if (m.CustomerId.HasValue && !await Db.Customers.VisibleTo(User, Db).AnyAsync(c => c.Id == m.CustomerId)) return NotFoundError();
        byte[]? receipt = null;
        if (m.Receipt != null)
        {
            try { receipt = Convert.FromBase64String(m.Receipt.Base64); } catch (FormatException) { return Error(400, "bad_receipt", I18n.T("Ảnh hoá đơn không hợp lệ.")); }
            var isJpeg = receipt.Length > 3 && receipt[0] == 0xFF && receipt[1] == 0xD8;
            var isPng = receipt.Length > 3 && receipt[0] == 0x89 && receipt[1] == 0x50;
            if (receipt.Length > 5_000_000 || !(isJpeg || isPng)) return Error(400, "bad_receipt", I18n.T("Ảnh hoá đơn phải là JPEG / PNG, tối đa 5 MB."));
        }
        var e = new Expense
        {
            Number = await svc.NextNumberAsync(), OwnerId = UserId, ExpenseDate = day, Category = TryEnum<ExpenseCategory>(m.Category, out var c) ? c : ExpenseCategory.Other,
            Amount = Math.Round(m.Amount, 0), Description = m.Description.Trim(), CustomerId = m.CustomerId, CreatedAt = DateTime.Now
        };
        Db.Expenses.Add(e);
        await Db.SaveChangesAsync();
        if (receipt != null)
        {
            var name = Path.GetFileName(m.Receipt!.FileName);
            await files.SaveBytesAsync(AttachmentTarget.Expense, e.Id, string.IsNullOrWhiteSpace(name) ? $"hoa-don-{e.Number}.jpg" : name, receipt, I18n.T("Ảnh hoá đơn chụp từ ứng dụng"), UserId);
            await Db.SaveChangesAsync();
        }
        string? error = null;
        if (m.Submit) error = await svc.SubmitAsync(e, UserId);
        return Ok(new { ok = true, e.Id, e.Number, status = e.Status.ToString(), error });
    }

    /// <summary>Ghi nhận đã bảo trì / sửa chữa thiết bị tại chỗ (hệ thống tính ngày bảo trì kế tiếp)</summary>
    [HttpPost("assets/{id:int}/visits")]
    public async Task<IActionResult> AssetVisit(int id, MobileAssetVisitInput m, [FromServices] AssetCareService care)
    {
        if (Need("Assets", PermissionService.Edit) is { } deny) return deny;
        var a = await VisibleAssets().FirstOrDefaultAsync(x => x.Id == id);
        if (a == null) return NotFoundError();
        var kind = TryEnum<AssetVisitKind>(m.Kind, out var k) ? k : AssetVisitKind.Maintenance;
        var day = (m.Date ?? DateTime.Today).Date;
        if (day > DateTime.Today.AddDays(1)) return Error(400, "bad_date", I18n.T("Ngày thực hiện không được ở tương lai."));
        await care.RecordVisitAsync(a, new AssetVisit { VisitDate = day, Kind = kind, Notes = string.IsNullOrWhiteSpace(m.Notes) ? null : m.Notes.Trim(), Cost = Math.Max(0, m.Cost ?? 0) }, UserId);
        return Ok(new { ok = true, nextDate = a.NextMaintenanceDate });
    }

    private static object Metrics(KpiRow r) => Enum.GetValues<KpiMetric>().Select(m => new
    {
        key = m.ToString(), label = m.GetDisplayName(), target = r.Target[m], actual = r.Actual[m], percent = r.Percent(m), money = SalesTarget.IsMoney(m)
    }).ToList();

    // ---------- Quản lý: KPI đội, công nợ, duyệt chiết khấu ----------

    [HttpGet("kpi")]
    public async Task<IActionResult> Kpi([FromServices] KpiService kpi, int? year, int? month)
    {
        if (Need("Kpi", PermissionService.View) is { } deny) return deny;
        var users = await kpi.SalesUsersAsync();
        if (!User.SeesAll()) users = users.Where(u => u.Id == UserId).ToList();
        var rows = await kpi.ComputeAsync(KpiPeriod.Month(year ?? DateTime.Today.Year, Math.Clamp(month ?? DateTime.Today.Month, 1, 12)), users);
        return Ok(new { total = Metrics(KpiService.Total(rows, new AppUser())), members = rows.Select(r => new { r.User.Id, r.User.FullName, metrics = Metrics(r) }) });
    }

    [HttpGet("receivables")]
    public async Task<IActionResult> Receivables()
    {
        if (Need("Invoices", PermissionService.View) is { } deny) return deny;
        var list = await Db.Invoices.VisibleTo(User, Db).AsNoTracking()
            .Where(i => (i.Status == InvoiceStatus.Issued || i.Status == InvoiceStatus.PartiallyPaid) && i.Total > i.PaidAmount)
            .OrderBy(i => i.DueDate)
            .Select(i => new { i.Id, i.Number, Customer = i.Customer!.Name, i.CustomerId, i.DueDate, Outstanding = i.Total - i.PaidAmount })
            .ToListAsync();
        var today = DateTime.Today;
        return Ok(new { total = list.Sum(x => x.Outstanding), overdue = list.Where(x => x.DueDate < today).Sum(x => x.Outstanding), items = list.Take(100) });
    }

    [HttpGet("approvals")]
    public async Task<IActionResult> Approvals([FromServices] PricingService pricing)
    {
        if (Need("Quotes", PermissionService.View) is { } deny) return deny;
        var policy = await pricing.PolicyAsync();
        var list = await Db.Quotes.AsNoTracking().Include(q => q.Customer).Include(q => q.Owner)
            .Where(q => q.ApprovalStatus == QuoteApproval.Pending).OrderBy(q => q.Id).ToListAsync();
        return Ok(new
        {
            data = list.Where(q => CanDecide(policy, q)).Select(q => new
            {
                q.Id, q.Number, Customer = q.Customer?.Name, Owner = q.Owner?.FullName, q.Total, Discount = q.EffectiveDiscount, q.QuoteDate
            })
        });
    }

    private bool CanDecide(DiscountPolicy policy, Quote q) =>
        PricingService.CanApprove(User, policy, q.EffectiveDiscount) && (q.OwnerId != UserId || User.IsInRole(AppRoles.Admin));

    [HttpPost("approvals/quotes/{id:int}")]
    public async Task<IActionResult> Decide(int id, MobileDecisionInput m, [FromServices] PricingService pricing, [FromServices] NotificationService notify)
    {
        if (Need("Quotes", PermissionService.Edit) is { } deny) return deny;
        var q = await Db.Quotes.FirstOrDefaultAsync(x => x.Id == id);
        if (q == null) return NotFoundError();
        if (q.ApprovalStatus != QuoteApproval.Pending) return Error(409, "already_decided", I18n.T("Báo giá đã được xử lý."));
        if (!CanDecide(await pricing.PolicyAsync(), q))
            return Error(403, "forbidden", I18n.T("Bạn không đủ hạn mức để duyệt chiết khấu {0}% (hoặc không thể tự duyệt báo giá của mình).", q.EffectiveDiscount.ToString("0.##")));
        if (!m.Approve && string.IsNullOrWhiteSpace(m.Note)) return Error(400, "note_required", I18n.T("Vui lòng nhập lý do từ chối."));
        q.ApprovalStatus = m.Approve ? QuoteApproval.Approved : QuoteApproval.Rejected;
        q.DiscountApprovedById = UserId; q.DiscountApprovedAt = DateTime.Now;
        q.ApprovalNote = string.IsNullOrWhiteSpace(m.Note) ? null : m.Note.Trim();
        notify.Add(q.OwnerId, "approval",
            m.Approve ? I18n.T("{0} đã duyệt chiết khấu báo giá {1}", User.GetFullName(), q.Number) : I18n.T("{0} từ chối chiết khấu báo giá {1}", User.GetFullName(), q.Number),
            $"/Quotes/Details/{q.Id}", UserId, q.ApprovalNote);
        await Db.SaveChangesAsync();
        return Ok(new { ok = true });
    }

    // ---------- Lịch làm việc ----------

    [HttpGet("activities")]
    public async Task<IActionResult> Activities(string scope = "upcoming", int? customerId = null)
    {
        if (Need("Activities", PermissionService.View) is { } deny) return deny;
        var today = DateTime.Today;
        var q = Db.Activities.VisibleTo(User).AsNoTracking();
        if (customerId.HasValue) q = q.Where(a => a.CustomerId == customerId);
        q = scope switch
        {
            "today" => q.Where(a => a.Status == ActivityStatus.Planned && a.DueDate >= today && a.DueDate < today.AddDays(1)).OrderBy(a => a.DueDate),
            "overdue" => q.Where(a => a.Status == ActivityStatus.Planned && a.DueDate < DateTime.Now).OrderBy(a => a.DueDate),
            "done" => q.Where(a => a.Status == ActivityStatus.Completed).OrderByDescending(a => a.CompletedAt),
            "all" => q.OrderByDescending(a => a.DueDate),
            _ => q.Where(a => a.Status == ActivityStatus.Planned).OrderBy(a => a.DueDate)
        };
        var data = await q.Take(100).Select(a => new
        {
            a.Id, Type = a.Type.ToString(), a.Subject, a.DueDate, Status = a.Status.ToString(), a.Description, a.CustomerId, a.LeadId, a.OpportunityId, a.TicketId,
            Related = a.Customer != null ? a.Customer.Name : a.Lead != null ? a.Lead.FullName : null
        }).ToListAsync();
        return Ok(new { data });
    }

    [HttpPost("activities")]
    public async Task<IActionResult> CreateActivity(MobileActivityInput m)
    {
        if (Need("Activities", PermissionService.Create) is { } deny) return deny;
        var type = TryEnum<ActivityType>(m.Type, out var t) ? t : ActivityType.Call;
        if (type != ActivityType.Task && m.CustomerId == null && m.LeadId == null && m.OpportunityId == null)
            return Error(400, "validation_failed", I18n.T("Hoạt động cần gắn với ít nhất một khách hàng, lead hoặc cơ hội."));
        if (m.CustomerId.HasValue && !await Db.Customers.VisibleTo(User, Db).AnyAsync(x => x.Id == m.CustomerId)) return NotFoundError();
        if (m.OpportunityId.HasValue && !await Db.Opportunities.VisibleTo(User, Db).AnyAsync(x => x.Id == m.OpportunityId)) return NotFoundError();
        var lead = m.LeadId.HasValue ? await Db.Leads.VisibleTo(User, Db).FirstOrDefaultAsync(x => x.Id == m.LeadId) : null;
        if (m.LeadId.HasValue && lead == null) return NotFoundError();

        var a = new Activity
        {
            Type = type, Subject = m.Subject.Trim(), DueDate = m.DueDate ?? DateTime.Now, Description = m.Description,
            CustomerId = m.CustomerId, LeadId = m.LeadId, OpportunityId = m.OpportunityId, OwnerId = UserId, CreatedAt = DateTime.Now,
            Status = m.Done ? ActivityStatus.Completed : ActivityStatus.Planned, CompletedAt = m.Done ? DateTime.Now : null
        };
        Db.Activities.Add(a);
        if (lead is { Status: LeadStatus.New }) lead.Status = LeadStatus.Contacted;
        await Db.SaveChangesAsync();
        return Ok(new { a.Id });
    }

    [HttpPost("activities/{id:int}/complete")]
    public async Task<IActionResult> Complete(int id, MobileResultInput m)
    {
        if (Need("Activities", PermissionService.Edit) is { } deny) return deny;
        var a = await Db.Activities.FirstOrDefaultAsync(x => x.Id == id);
        if (a == null || !User.CanAccess(a)) return NotFoundError();
        if (a.IsTicketMain && a.TicketId.HasValue) return Error(400, "ticket_task", I18n.T("Việc chính của phiếu hỗ trợ tự hoàn thành khi phiếu được giải quyết."));
        a.Status = ActivityStatus.Completed;
        a.CompletedAt = DateTime.Now;
        if (!string.IsNullOrWhiteSpace(m.Result))
            a.Description = string.IsNullOrWhiteSpace(a.Description) ? m.Result : a.Description + "\n" + m.Result;
        await Db.SaveChangesAsync();
        return Ok(new { ok = true });
    }

    // ---------- Thông báo ----------

    [HttpGet("notifications")]
    public async Task<IActionResult> Notifications() => Ok(new
    {
        data = await Db.Notifications.AsNoTracking().Where(n => n.UserId == UserId).OrderByDescending(n => n.Id).Take(60)
            .Select(n => new { n.Id, n.Type, n.Title, n.Body, n.Url, n.IsRead, n.CreatedAt }).ToListAsync()
    });

    [HttpPost("notifications/read")]
    public async Task<IActionResult> ReadNotifications(int? id)
    {
        var stamp = DateTime.Now;
        await Db.Notifications.Where(n => n.UserId == UserId && !n.IsRead && (id == null || n.Id == id))
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true).SetProperty(n => n.ReadAt, stamp));
        return Ok(new { ok = true });
    }

    // ---------- Khách hàng ----------

    /// <summary>Tên khách hàng theo danh sách Id (dùng cho màn hình cơ hội)</summary>
    [HttpGet("customer-names")]
    public async Task<IActionResult> CustomerNames([FromQuery] int[] ids)
    {
        if (Need("Customers", PermissionService.View) is { } deny) return deny;
        var take = ids.Take(200).ToArray();
        return Ok(new { data = await Db.Customers.VisibleTo(User, Db).Where(c => take.Contains(c.Id)).Select(c => new { c.Id, c.Name }).ToListAsync() });
    }

    /// <summary>Hiện số điện thoại / email đang bị che (ghi nhật ký truy xuất)</summary>
    [HttpGet("reveal")]
    public async Task<IActionResult> Reveal(string type, int id, [FromServices] PrivacyService privacy)
    {
        var visible = type switch
        {
            nameof(Contact) => await Db.Contacts.VisibleTo(User, Db).AnyAsync(x => x.Id == id),
            nameof(Lead) => await Db.Leads.VisibleTo(User, Db).AnyAsync(x => x.Id == id),
            nameof(Customer) => await Db.Customers.VisibleTo(User, Db).AnyAsync(x => x.Id == id),
            _ => false
        };
        if (!visible) return NotFoundError();
        var s = await privacy.SubjectAsync(type, id);
        if (s == null) return NotFoundError();
        DataAccessLog.Write(Db, "Reveal", I18n.T("Xem thông tin liên hệ: {0}", s.Value.Name), null, $"{type} #{id}");
        await Db.SaveChangesAsync();
        // "number" / "mail": đặt tên khác để bộ lọc che dữ liệu không che lại kết quả đã được phép xem
        var card = type == nameof(Customer) ? await Db.Customers.Where(c => c.Id == id).Select(c => c.IdNumber).FirstOrDefaultAsync() : null;
        return Ok(new { number = s.Value.Phone, mail = s.Value.Email, card });
    }

    // ---------- Phiếu hỗ trợ (cùng vùng dữ liệu và quy tắc với web) ----------

    [HttpGet("tickets")]
    public async Task<IActionResult> Tickets(string scope = "open", string? q = null)
    {
        if (Need("Tickets", PermissionService.View) is { } deny) return deny;
        var query = Db.Tickets.VisibleTickets(User).AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(t => t.Number.Contains(q) || t.Subject.Contains(q) || t.Customer!.Name.Contains(q));
        if (scope != "all")
            query = query.Where(t => t.Status == TicketStatus.New || t.Status == TicketStatus.InProgress || t.Status == TicketStatus.WaitingCustomer);
        if (scope == "mine") query = query.Where(t => t.OwnerId == UserId);
        var list = await query.Include(t => t.Customer).OrderByDescending(t => t.Id).Take(100).ToListAsync();
        return Ok(new { data = list.Select(TicketRow) });
    }

    private static object TicketRow(Ticket t) => new
    {
        t.Id, t.Number, t.Subject, Customer = t.Customer?.Name, t.CustomerId,
        Status = t.Status.ToString(), StatusLabel = t.Status.GetDisplayName(), Priority = t.Priority.ToString(), PriorityLabel = t.Priority.GetDisplayName(),
        t.ResolveDueAt, Overdue = t.IsOpen && t.ResolveDueAt < DateTime.Now, t.OwnerId, t.CreatedAt
    };

    /// <summary>Khách hàng được chọn khi tạo phiếu: bộ phận CSKH chọn được mọi khách (chỉ trả mã và tên)</summary>
    private IQueryable<Customer> TicketCustomers() => User.IsSupportDesk() ? Db.Customers : Db.Customers.Where(c => c.OwnerId == UserId);

    [HttpGet("ticket-customers")]
    public async Task<IActionResult> TicketCustomerList(string q)
    {
        if (Need("Tickets", PermissionService.Create) is { } deny) return deny;
        return Ok(new { data = await TicketCustomers().Where(c => c.Name.Contains(q) || c.Code.Contains(q)).OrderBy(c => c.Name).Take(20).Select(c => new { c.Id, c.Name }).ToListAsync() });
    }

    [HttpPost("tickets")]
    public async Task<IActionResult> CreateTicket(MobileTicketInput m)
    {
        if (Need("Tickets", PermissionService.Create) is { } deny) return deny;
        if (!await TicketCustomers().AnyAsync(c => c.Id == m.CustomerId)) return Error(400, "invalid_customer", I18n.T("Vui lòng chọn khách hàng"));
        var prefix = $"YC-{DateTime.Today:yyyy}-";
        var n = await Db.Tickets.IgnoreQueryFilters().CountAsync(x => x.Number.StartsWith(prefix)) + 1;
        string no;
        do no = $"{prefix}{n++:0000}"; while (await Db.Tickets.IgnoreQueryFilters().AnyAsync(x => x.Number == no));
        var owner = User.IsSupportDesk() ? UserId : (int?)null;
        var t = new Ticket
        {
            Number = no, Subject = m.Subject.Trim(), Description = m.Description, CustomerId = m.CustomerId, Channel = TicketChannel.Phone,
            Priority = TryEnum<TicketPriority>(m.Priority, out var p) ? p : TicketPriority.Normal,
            OwnerId = owner, Status = owner.HasValue ? TicketStatus.InProgress : TicketStatus.New, CreatedById = UserId, CreatedAt = DateTime.Now
        };
        t.ApplySla();
        Db.Tickets.Add(t);
        Log(t, I18n.T("Tiếp nhận yêu cầu qua kênh {0}.", t.Channel.GetDisplayName()));
        await TicketWork.SyncAsync(Db, t, false);
        await Db.SaveChangesAsync();
        return Ok(new { t.Id, t.Number });
    }

    private async Task<Ticket?> LoadTicketAsync(int id)
    {
        var t = await Db.Tickets.Include(x => x.Customer).FirstOrDefaultAsync(x => x.Id == id);
        if (t == null) return null;
        if (User.CanAccessTicket(t, t.Customer?.OwnerId)) return t;
        return await Db.Activities.AnyAsync(a => a.TicketId == t.Id && a.OwnerId == UserId) ? t : null;
    }

    [HttpGet("tickets/{id:int}")]
    public async Task<IActionResult> Ticket(int id)
    {
        if (Need("Tickets", PermissionService.View) is { } deny) return deny;
        var t = await LoadTicketAsync(id);
        if (t == null) return NotFoundError();
        var comments = await Db.Tickets.Where(x => x.Id == id).SelectMany(x => x.Comments).OrderBy(c => c.CreatedAt)
            .Select(c => new { c.Id, c.Body, c.IsInternal, c.IsSystem, Author = c.Author != null ? c.Author.FullName : null, c.CreatedAt }).ToListAsync();
        return Ok(new { ticket = TicketRow(t), t.Description, t.Resolution, t.IsOpen, comments });
    }

    private void Log(Ticket t, string text) =>
        t.Comments.Add(new TicketComment { Body = text, IsSystem = true, IsInternal = true, AuthorId = UserId, CreatedAt = DateTime.Now });

    private async Task SaveTicketAsync(Ticket t)
    {
        t.UpdatedAt = DateTime.Now;
        await TicketWork.SyncAsync(Db, t, false);
        await Db.SaveChangesAsync();
    }

    [HttpPost("tickets/{id:int}/comments")]
    public async Task<IActionResult> Comment(int id, MobileCommentInput m)
    {
        if (Need("Tickets", PermissionService.Edit) is { } deny) return deny;
        var t = await LoadTicketAsync(id);
        if (t == null) return NotFoundError();
        var now = DateTime.Now;
        t.Comments.Add(new TicketComment { Body = m.Body.Trim(), IsInternal = m.IsInternal, AuthorId = UserId, CreatedAt = now });
        if (!m.IsInternal && t.IsOpen)
        {
            t.FirstResponseAt ??= now;
            if (t.Status == TicketStatus.New) t.Status = TicketStatus.InProgress;
            t.OwnerId ??= User.IsSupportDesk() ? UserId : null;
        }
        await SaveTicketAsync(t);
        return Ok(new { ok = true });
    }

    /// <summary>take = nhận xử lý, progress / waiting = đổi trạng thái, resolve = đã giải quyết (bắt buộc ghi cách giải quyết)</summary>
    [HttpPost("tickets/{id:int}/action")]
    public async Task<IActionResult> TicketAction(int id, MobileTicketActionInput m)
    {
        if (Need("Tickets", PermissionService.Edit) is { } deny) return deny;
        var t = await LoadTicketAsync(id);
        if (t == null) return NotFoundError();
        if (!t.IsOpen) return Error(409, "closed", I18n.T("Phiếu đã đóng hoặc đã giải quyết."));
        var now = DateTime.Now;
        switch (m.Action)
        {
            case "take":
                if (!User.IsSupportDesk() && t.OwnerId != UserId) return Error(403, "forbidden", I18n.T("Bạn không có quyền thực hiện thao tác này."));
                t.OwnerId = UserId;
                if (t.Status == TicketStatus.New) t.Status = TicketStatus.InProgress;
                Log(t, I18n.T("{0} nhận xử lý phiếu.", User.GetFullName()));
                break;
            case "progress":
            case "waiting":
                var status = m.Action == "waiting" ? TicketStatus.WaitingCustomer : TicketStatus.InProgress;
                if (t.Status != status) Log(t, I18n.T("Chuyển trạng thái: {0} → {1}.", t.Status.GetDisplayName(), status.GetDisplayName()));
                t.Status = status;
                break;
            case "resolve":
                var resolution = m.Resolution?.Trim();
                if (string.IsNullOrEmpty(resolution)) return Error(400, "resolution_required", I18n.T("Vui lòng ghi cách giải quyết."));
                t.Resolution = resolution.Length > 2000 ? resolution[..2000] : resolution;
                t.Status = TicketStatus.Resolved;
                t.ResolvedAt = now;
                t.FirstResponseAt ??= now;
                t.OwnerId ??= UserId;
                Log(t, I18n.T("Đã giải quyết.") + (now > t.ResolveDueAt ? " " + I18n.T("(trễ hạn SLA)") : ""));
                break;
            default:
                return Error(400, "invalid_action", I18n.T("Dữ liệu không hợp lệ."));
        }
        await SaveTicketAsync(t);
        return Ok(new { ok = true });
    }
}

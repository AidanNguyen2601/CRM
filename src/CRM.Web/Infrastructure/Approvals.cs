using System.Security.Claims;
using CRM.Web.Data;
using CRM.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Infrastructure;

/// <summary>Một cấp duyệt trong chính sách: áp dụng khi số tiền xét ≥ MinAmount</summary>
public class ApprovalLevelDef
{
    public decimal MinAmount { get; set; }
    /// <summary>Vai trò duyệt (Manager = quản lý cùng đơn vị / cấp trên; Admin = quản trị) – bỏ trống nếu chỉ định người cụ thể</summary>
    public string? Role { get; set; }
    public int? UserId { get; set; }
    public string? Label { get; set; }
}

public class ApprovalKindPolicy
{
    public bool Enabled { get; set; }
    public List<ApprovalLevelDef> Levels { get; set; } = new();
}

/// <summary>Chính sách duyệt nhiều cấp (AppSettings "approval.policy")</summary>
public class ApprovalPolicy
{
    public const string Key = "approval.policy";
    /// <summary>Ký hợp đồng: số tiền xét = giá trị hợp đồng (tổng thanh toán)</summary>
    public ApprovalKindPolicy Contract { get; set; } = new()
    {
        Enabled = false,
        Levels = new() { new() { MinAmount = 500_000_000, Role = AppRoles.Manager, Label = "Quản lý" }, new() { MinAmount = 2_000_000_000, Role = AppRoles.Admin, Label = "Giám đốc" } }
    };
    /// <summary>Vượt hạn mức tín dụng: số tiền xét = phần vượt hạn mức</summary>
    public ApprovalKindPolicy Credit { get; set; } = new()
    {
        Enabled = true,
        Levels = new() { new() { MinAmount = 0, Role = AppRoles.Manager, Label = "Quản lý" }, new() { MinAmount = 500_000_000, Role = AppRoles.Admin, Label = "Giám đốc" } }
    };

    /// <summary>Hoàn tiền khiếu nại: số tiền xét = số tiền hoàn</summary>
    public ApprovalKindPolicy Refund { get; set; } = new()
    {
        Enabled = true,
        Levels = new() { new() { MinAmount = 0, Role = AppRoles.Manager, Label = "Quản lý" }, new() { MinAmount = 50_000_000, Role = AppRoles.Admin, Label = "Giám đốc" } }
    };

    /// <summary>Chi phí bán hàng: số tiền xét = số tiền chi</summary>
    public ApprovalKindPolicy Expense { get; set; } = new()
    {
        Enabled = true,
        Levels = new() { new() { MinAmount = 0, Role = AppRoles.Manager, Label = "Quản lý" }, new() { MinAmount = 20_000_000, Role = AppRoles.Admin, Label = "Giám đốc" } }
    };

    /// <summary>Đơn mua hàng: số tiền xét = tổng giá trị đơn (gồm VAT); dưới cấp thấp nhất thì đặt hàng ngay</summary>
    public ApprovalKindPolicy Purchase { get; set; } = new()
    {
        Enabled = true,
        Levels = new() { new() { MinAmount = 20_000_000, Role = AppRoles.Manager, Label = "Quản lý" }, new() { MinAmount = 200_000_000, Role = AppRoles.Admin, Label = "Giám đốc" } }
    };

    public ApprovalKindPolicy For(ApprovalKind k) => k switch { ApprovalKind.Contract => Contract, ApprovalKind.Refund => Refund, ApprovalKind.Expense => Expense, ApprovalKind.Purchase => Purchase, _ => Credit };

    /// <summary>Các cấp phải duyệt cho số tiền xét (rỗng = không cần duyệt)</summary>
    public List<ApprovalLevelDef> LevelsFor(ApprovalKind k, decimal amount)
    {
        var p = For(k);
        return p.Enabled ? p.Levels.Where(l => amount >= l.MinAmount).OrderBy(l => l.MinAmount).ToList() : new();
    }
}

/// <summary>Luồng duyệt nhiều cấp dùng chung: gửi đề nghị, duyệt tuần tự từng cấp, uỷ quyền khi vắng, thông báo người duyệt</summary>
public class ApprovalService
{
    private readonly CrmDbContext _db;
    private readonly SettingsStore _settings;
    private readonly NotificationService _notify;
    private readonly BranchDirectory _branches;
    public ApprovalService(CrmDbContext db, SettingsStore settings, NotificationService notify, BranchDirectory branches) { _db = db; _settings = settings; _notify = notify; _branches = branches; }

    public Task<ApprovalPolicy> PolicyAsync() => _settings.GetAsync<ApprovalPolicy>(ApprovalPolicy.Key);

    public static string EntityUrl(string type, int id) => type switch
    {
        nameof(Contract) => $"/Contracts/Details/{id}", nameof(Invoice) => $"/Invoices/Details/{id}", nameof(Quote) => $"/Quotes/Details/{id}",
        nameof(Refund) => $"/Complaints/RefundOf/{id}", nameof(Expense) => $"/Expenses/Details/{id}", nameof(PurchaseOrder) => $"/Purchases/Details/{id}", _ => "/Approvals"
    };

    /// <summary>Đề nghị gần nhất của chứng từ</summary>
    public Task<ApprovalRequest?> LatestAsync(ApprovalKind kind, string type, int id) =>
        _db.ApprovalRequests.Include(r => r.Steps).Include(r => r.RequestedBy).AsNoTracking()
            .Where(r => r.Kind == kind && r.EntityType == type && r.EntityId == id).OrderByDescending(r => r.Id).FirstOrDefaultAsync();

    /// <summary>Chứng từ đã được duyệt với đúng số tiền hiện tại</summary>
    public async Task<bool> IsApprovedAsync(ApprovalKind kind, string type, int id, decimal amount) =>
        (await LatestAsync(kind, type, id)) is { Status: ApprovalStatus.Approved } r && r.Amount == amount;

    /// <summary>
    /// Gửi đề nghị duyệt. amount = số tiền của chứng từ (đổi số tiền thì phải duyệt lại); levelAmount = số tiền xét để chọn cấp duyệt
    /// (hợp đồng: giá trị; vượt hạn mức: phần vượt). Đề nghị cũ đang chờ của chứng từ bị rút lại.
    /// </summary>
    public async Task<(ApprovalRequest? Request, string? Error)> SubmitAsync(ApprovalKind kind, string type, int id, string title, decimal amount, decimal levelAmount, int branchId, string? reason, int userId)
    {
        var policy = await PolicyAsync();
        var levels = policy.LevelsFor(kind, levelAmount);
        if (levels.Count == 0) return (null, I18n.T("Chứng từ này không cần duyệt."));
        foreach (var old in await _db.ApprovalRequests.Include(r => r.Steps).Where(r => r.Kind == kind && r.EntityType == type && r.EntityId == id && r.Status == ApprovalStatus.Pending).ToListAsync())
            Close(old, ApprovalStatus.Cancelled);
        var r = new ApprovalRequest
        {
            Kind = kind, EntityType = type, EntityId = id, Title = Cut(title, 300)!, Amount = amount, BranchId = branchId, Reason = Cut(reason?.Trim(), 1000),
            RequestedById = userId, RequestedAt = DateTime.Now, CurrentLevel = 1
        };
        for (var i = 0; i < levels.Count; i++)
            r.Steps.Add(new ApprovalStep { Level = i + 1, Label = Cut(levels[i].Label, 100), ApproverRole = levels[i].UserId.HasValue ? null : levels[i].Role ?? AppRoles.Manager, ApproverUserId = levels[i].UserId, Status = i == 0 ? ApprovalStepStatus.Pending : ApprovalStepStatus.Waiting });
        _db.ApprovalRequests.Add(r);
        await _db.SaveChangesAsync();
        await NotifyApproversAsync(r, r.Steps[0], userId);
        await _db.SaveChangesAsync();
        return (r, null);
    }

    private static void Close(ApprovalRequest r, ApprovalStatus status)
    {
        r.Status = status; r.DecidedAt = DateTime.Now;
        foreach (var s in r.Steps.Where(s => s.Status is ApprovalStepStatus.Waiting or ApprovalStepStatus.Pending)) s.Status = ApprovalStepStatus.Skipped;
    }

    private sealed record UserInfo(int Id, string Role, int BranchId, bool IsActive, string FullName);

    /// <summary>Những người có quyền duyệt một cấp (chưa tính uỷ quyền), không gồm người gửi đề nghị (trừ quản trị)</summary>
    private async Task<List<UserInfo>> DirectApproversAsync(ApprovalRequest r, ApprovalStep s)
    {
        var users = await _db.Users.AsNoTracking().Where(u => u.IsActive).Select(u => new UserInfo(u.Id, u.Role, u.BranchId, u.IsActive, u.FullName)).ToListAsync();
        var chain = _branches.Get().Ancestors(r.BranchId);
        IEnumerable<UserInfo> list = s.ApproverUserId is int uid ? users.Where(u => u.Id == uid)
            : s.ApproverRole == AppRoles.Admin ? users.Where(u => u.Role == AppRoles.Admin)
            : users.Where(u => u.Role == AppRoles.Manager && chain.Contains(u.BranchId));
        var result = list.Where(u => u.Id != r.RequestedById).ToList();
        // Không có ai đúng điều kiện (vd. đơn vị chưa có quản lý) → quản trị duyệt thay
        if (result.Count == 0) result = users.Where(u => u.Role == AppRoles.Admin && u.Id != r.RequestedById).ToList();
        if (result.Count == 0) result = users.Where(u => u.Role == AppRoles.Admin).ToList();
        return result;
    }

    private async Task<List<int>> DelegatesOfAsync(IEnumerable<int> userIds)
    {
        var today = DateTime.Today; var ids = userIds.ToList();
        return await _db.ApprovalDelegations.Where(d => ids.Contains(d.FromUserId) && d.FromDate <= today && d.ToDate >= today).Select(d => d.ToUserId).Distinct().ToListAsync();
    }

    /// <summary>Người dùng có được duyệt cấp hiện tại của đề nghị không (trực tiếp, là quản trị, hoặc được uỷ quyền)</summary>
    public async Task<bool> CanDecideAsync(ApprovalRequest r, ClaimsPrincipal user, int userId)
    {
        if (r.Status != ApprovalStatus.Pending) return false;
        var step = r.Steps.FirstOrDefault(s => s.Level == r.CurrentLevel && s.Status == ApprovalStepStatus.Pending);
        if (step == null) return false;
        if (user.IsInRole(AppRoles.Admin)) return true;
        if (r.RequestedById == userId) return false;
        var direct = await DirectApproversAsync(r, step);
        if (direct.Any(u => u.Id == userId)) return true;
        return (await DelegatesOfAsync(direct.Select(u => u.Id))).Contains(userId);
    }

    private async Task NotifyApproversAsync(ApprovalRequest r, ApprovalStep s, int? actorId)
    {
        var direct = await DirectApproversAsync(r, s);
        var ids = direct.Select(u => u.Id).Concat(await DelegatesOfAsync(direct.Select(u => u.Id))).Where(id => id != actorId).Distinct();
        var levels = r.Steps.Count;
        foreach (var id in ids)
            _notify.Add(id, "approval", I18n.T("Đề nghị duyệt ({0}/{1}): {2}", s.Level, levels, r.Title), $"/Approvals/Details/{r.Id}", actorId,
                I18n.T("{0}: {1} đ", r.Kind.GetDisplayName(), r.Amount.ToMoney()));
    }

    /// <summary>Duyệt / từ chối cấp hiện tại. Duyệt cấp cuối → đề nghị được duyệt; từ chối ở bất kỳ cấp nào → đề nghị bị từ chối.</summary>
    public async Task<string?> DecideAsync(int requestId, bool approve, string? comment, ClaimsPrincipal user, int userId)
    {
        var r = await _db.ApprovalRequests.Include(x => x.Steps).FirstOrDefaultAsync(x => x.Id == requestId);
        if (r == null) return I18n.T("Không tìm thấy đề nghị duyệt.");
        if (!await CanDecideAsync(r, user, userId)) return I18n.T("Bạn không có quyền duyệt cấp này của đề nghị (hoặc đề nghị đã được xử lý).");
        if (!approve && string.IsNullOrWhiteSpace(comment)) return I18n.T("Vui lòng nhập lý do từ chối.");
        var step = r.Steps.First(s => s.Level == r.CurrentLevel);
        step.Status = approve ? ApprovalStepStatus.Approved : ApprovalStepStatus.Rejected;
        step.DecidedById = userId; step.DecidedAt = DateTime.Now; step.Comment = Cut(comment?.Trim(), 1000);
        var url = $"/Approvals/Details/{r.Id}";
        if (!approve)
        {
            Close(r, ApprovalStatus.Rejected);
            _notify.Add(r.RequestedById, "approval", I18n.T("Đề nghị bị từ chối: {0}", r.Title), url, userId, step.Comment);
            if (r.Kind == ApprovalKind.Expense && await _db.Expenses.FirstOrDefaultAsync(x => x.Id == r.EntityId && x.Status == ExpenseStatus.Submitted) is { } exp)
            { exp.Status = ExpenseStatus.Rejected; exp.DecidedAt = DateTime.Now; exp.RejectReason = Cut(step.Comment, 500); }
            if (r.Kind == ApprovalKind.Purchase && await _db.PurchaseOrders.FirstOrDefaultAsync(x => x.Id == r.EntityId && x.Status == PurchaseStatus.Pending) is { } po)
            { po.Status = PurchaseStatus.Draft; po.RejectReason = Cut(step.Comment, 500); }
        }
        else if (r.Steps.FirstOrDefault(s => s.Level == r.CurrentLevel + 1) is { } next)
        {
            r.CurrentLevel = next.Level; next.Status = ApprovalStepStatus.Pending;
            await NotifyApproversAsync(r, next, userId);
            _notify.Add(r.RequestedById, "approval", I18n.T("Đề nghị đã qua cấp {0}/{1}: {2}", step.Level, r.Steps.Count, r.Title), url, userId, step.Comment);
        }
        else
        {
            r.Status = ApprovalStatus.Approved; r.DecidedAt = DateTime.Now;
            // Phiếu chi hoàn tiền được duyệt đủ cấp → chờ chi
            if (r.Kind == ApprovalKind.Refund && r.EntityType == nameof(Refund)
                && await _db.Refunds.FirstOrDefaultAsync(x => x.Id == r.EntityId && x.Status == RefundStatus.Pending && x.Amount == r.Amount) is { } refund)
                refund.Status = RefundStatus.Approved;
            // Phiếu chi phí được duyệt đủ cấp
            if (r.Kind == ApprovalKind.Expense && r.EntityType == nameof(Expense)
                && await _db.Expenses.FirstOrDefaultAsync(x => x.Id == r.EntityId && x.Status == ExpenseStatus.Submitted && x.Amount == r.Amount) is { } exp)
            { exp.Status = ExpenseStatus.Approved; exp.DecidedAt = DateTime.Now; }
            // Đơn mua được duyệt đủ cấp → đã đặt hàng
            if (r.Kind == ApprovalKind.Purchase && r.EntityType == nameof(PurchaseOrder)
                && await _db.PurchaseOrders.FirstOrDefaultAsync(x => x.Id == r.EntityId && x.Status == PurchaseStatus.Pending && x.Total == r.Amount) is { } po)
            { po.Status = PurchaseStatus.Ordered; po.OrderedAt = DateTime.Now; }
            _notify.Add(r.RequestedById, "approval", I18n.T("Đề nghị đã được duyệt: {0}", r.Title), EntityUrl(r.EntityType, r.EntityId), userId, step.Comment);
        }
        await _db.SaveChangesAsync();
        return null;
    }

    /// <summary>Người gửi (hoặc quản lý) rút lại đề nghị đang chờ</summary>
    public async Task<string?> CancelAsync(int requestId, ClaimsPrincipal user, int userId)
    {
        var r = await _db.ApprovalRequests.Include(x => x.Steps).FirstOrDefaultAsync(x => x.Id == requestId);
        if (r == null || r.Status != ApprovalStatus.Pending) return I18n.T("Đề nghị không còn chờ duyệt.");
        if (r.RequestedById != userId && !user.IsInRole(AppRoles.Admin) && !user.IsInRole(AppRoles.Manager)) return I18n.T("Chỉ người gửi đề nghị hoặc quản lý mới rút lại được.");
        Close(r, ApprovalStatus.Cancelled);
        // Rút đề nghị chi phí → phiếu quay về nháp để sửa
        if (r.Kind == ApprovalKind.Expense && await _db.Expenses.FirstOrDefaultAsync(x => x.Id == r.EntityId && x.Status == ExpenseStatus.Submitted) is { } exp) exp.Status = ExpenseStatus.Draft;
        if (r.Kind == ApprovalKind.Purchase && await _db.PurchaseOrders.FirstOrDefaultAsync(x => x.Id == r.EntityId && x.Status == PurchaseStatus.Pending) is { } po) po.Status = PurchaseStatus.Draft;
        await _db.SaveChangesAsync();
        return null;
    }

    /// <summary>Đề nghị đang chờ mà người dùng duyệt được ở cấp hiện tại</summary>
    public async Task<List<ApprovalRequest>> PendingForAsync(ClaimsPrincipal user, int userId)
    {
        var pending = await _db.ApprovalRequests.Include(r => r.Steps).Include(r => r.RequestedBy).AsNoTracking()
            .Where(r => r.Status == ApprovalStatus.Pending).OrderBy(r => r.RequestedAt).Take(500).ToListAsync();
        var list = new List<ApprovalRequest>();
        foreach (var r in pending) if (await CanDecideAsync(r, user, userId)) list.Add(r);
        return list;
    }

    private static string? Cut(string? s, int n) => s == null ? null : s.Length <= n ? s : s[..n];
}

/// <summary>Chính sách hạn mức tín dụng (AppSettings "credit.policy")</summary>
public class CreditPolicy
{
    public const string Key = "credit.policy";
    public bool Enabled { get; set; } = true;
    /// <summary>true: vượt hạn mức thì chặn phát hành hoá đơn / chấp nhận báo giá cho tới khi được duyệt; false: chỉ cảnh báo</summary>
    public bool Block { get; set; } = true;
    /// <summary>Xét cả khi khách chấp nhận báo giá (ngoài phát hành hoá đơn)</summary>
    public bool CheckQuotes { get; set; } = true;
}

/// <summary>Kết quả kiểm tra tín dụng của khách khi thêm một chứng từ</summary>
public record CreditCheck(decimal? Limit, decimal Exposure, decimal NewAmount, int? CreditDays, int MaxOverdueDays, decimal OverdueAmount)
{
    public decimal Total => Exposure + NewAmount;
    public bool OverLimit => Limit.HasValue && Total > Limit.Value;
    public bool OverDays => CreditDays.HasValue && MaxOverdueDays > CreditDays.Value;
    public bool Exceeded => OverLimit || OverDays;
    /// <summary>Số tiền xét chọn cấp duyệt: phần vượt hạn mức (quá hạn mà chưa vượt hạn mức → 0)</summary>
    public decimal Overrun => OverLimit ? Total - Limit!.Value : 0;
    public string Message => string.Join("; ", new[]
    {
        OverLimit ? I18n.T("Công nợ sau chứng từ này {0} đ vượt hạn mức {1} đ ({2} đ)", Total.ToMoney(), Limit!.Value.ToMoney(), Overrun.ToMoney()) : null,
        OverDays ? I18n.T("có hoá đơn quá hạn {0} ngày (tối đa {1} ngày, nợ quá hạn {2} đ)", MaxOverdueDays, CreditDays!.Value, OverdueAmount.ToMoney()) : null
    }.Where(x => x != null));
}

/// <summary>Kiểm tra hạn mức công nợ và số ngày quá hạn của khách hàng</summary>
public class CreditService
{
    private readonly CrmDbContext _db;
    private readonly SettingsStore _settings;
    private readonly ApprovalService _approvals;
    public CreditService(CrmDbContext db, SettingsStore settings, ApprovalService approvals) { _db = db; _settings = settings; _approvals = approvals; }

    /// <summary>
    /// Kiểm tra trước khi phát hành hoá đơn / chốt báo giá: khách vượt hạn mức mà chưa có đề nghị vượt hạn mức được duyệt (đúng số tiền) thì chặn;
    /// chế độ cảnh báo (hoặc không có cấp duyệt) thì cho làm kèm lời cảnh báo.
    /// </summary>
    public async Task<(bool Allowed, string? Warning)> GateAsync(int? customerId, decimal amount, string type, int id, bool isQuote)
    {
        var cp = await PolicyAsync();
        if (!cp.Enabled || customerId is not int cid || (isQuote && !cp.CheckQuotes)) return (true, null);
        var chk = await CheckAsync(cid, amount, isQuote ? null : id);
        if (!chk.Exceeded) return (true, null);
        var policy = await _approvals.PolicyAsync();
        if (!cp.Block || policy.LevelsFor(ApprovalKind.CreditOverride, chk.Overrun).Count == 0) return (true, I18n.T("Cảnh báo tín dụng: {0}.", chk.Message));
        if (await _approvals.IsApprovedAsync(ApprovalKind.CreditOverride, type, id, amount)) return (true, null);
        return (false, I18n.T("Khách hàng vượt hạn mức tín dụng: {0}. Gửi đề nghị duyệt vượt hạn mức trên trang này trước khi tiếp tục.", chk.Message));
    }

    public Task<CreditPolicy> PolicyAsync() => _settings.GetAsync<CreditPolicy>(CreditPolicy.Key);

    /// <summary>Công nợ hiện tại (hoá đơn đã phát hành còn phải thu, trừ hoá đơn excludeInvoiceId) và mức quá hạn của khách</summary>
    public async Task<CreditCheck> CheckAsync(int customerId, decimal newAmount, int? excludeInvoiceId = null)
    {
        var c = await _db.Customers.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == customerId).Select(x => new { x.CreditLimit, x.CreditDays }).FirstOrDefaultAsync();
        var today = DateTime.Today;
        var open = await _db.Invoices.IgnoreQueryFilters().AsNoTracking()
            .Where(i => i.CustomerId == customerId && (i.Status == InvoiceStatus.Issued || i.Status == InvoiceStatus.PartiallyPaid) && i.Total > i.PaidAmount && i.Id != (excludeInvoiceId ?? 0))
            .Select(i => new { Left = i.Total - i.PaidAmount, i.DueDate }).ToListAsync();
        var overdue = open.Where(i => i.DueDate.HasValue && i.DueDate.Value.Date < today).ToList();
        var maxDays = overdue.Count == 0 ? 0 : overdue.Max(i => (today - i.DueDate!.Value.Date).Days);
        return new CreditCheck(c?.CreditLimit, open.Sum(i => i.Left), newAmount, c?.CreditDays, maxDays, overdue.Sum(i => i.Left));
    }
}

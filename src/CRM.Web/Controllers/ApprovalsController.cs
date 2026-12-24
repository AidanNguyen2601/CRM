using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

/// <summary>Duyệt nhiều cấp: hộp việc chờ duyệt, đề nghị đã gửi, chi tiết từng đề nghị, cấu hình cấp duyệt / hạn mức, uỷ quyền khi vắng</summary>
public class ApprovalsController : CrmControllerBase
{
    private readonly ApprovalService _svc;
    private readonly SettingsStore _settings;
    public ApprovalsController(CrmDbContext db, ApprovalService svc, SettingsStore settings) : base(db) { _svc = svc; _settings = settings; }

    public async Task<IActionResult> Index(string tab = "mine")
    {
        ViewBag.Tab = tab;
        if (tab == "sent")
            ViewBag.List = await Db.ApprovalRequests.Include(r => r.Steps).Include(r => r.RequestedBy).AsNoTracking()
                .Where(r => r.RequestedById == CurrentUserId).OrderByDescending(r => r.Id).Take(100).ToListAsync();
        else if (tab == "all" && User.SeesAll())
            ViewBag.List = await Db.ApprovalRequests.Include(r => r.Steps).Include(r => r.RequestedBy).AsNoTracking()
                .OrderByDescending(r => r.Id).Take(200).ToListAsync();
        else
        {
            ViewBag.Tab = "mine";
            ViewBag.List = await _svc.PendingForAsync(User, CurrentUserId);
            // Chiết khấu báo giá chờ duyệt (cơ chế duyệt theo hạn mức chiết khấu riêng) cũng hiện trong hộp việc
            var policy = await HttpContext.RequestServices.GetRequiredService<PricingService>().PolicyAsync();
            var quotes = await Db.Quotes.Include(q => q.Customer).Include(q => q.Owner).AsNoTracking()
                .Where(q => q.ApprovalStatus == QuoteApproval.Pending).OrderBy(q => q.CreatedAt).Take(100).ToListAsync();
            ViewBag.Discounts = quotes.Where(q => PricingService.CanApprove(User, policy, q.EffectiveDiscount) && (q.OwnerId != CurrentUserId || User.IsInRole(AppRoles.Admin))).ToList();
        }
        var today = DateTime.Today;
        ViewBag.Delegations = await Db.ApprovalDelegations.Include(d => d.FromUser).Include(d => d.ToUser).AsNoTracking()
            .Where(d => d.ToDate >= today && (d.FromUserId == CurrentUserId || d.ToUserId == CurrentUserId || User.IsInRole(AppRoles.Admin)))
            .OrderBy(d => d.FromDate).ToListAsync();
        if (User.SeesAll())
            ViewBag.Users = new SelectList(await Db.Users.Where(u => u.IsActive && u.Id != CurrentUserId).OrderBy(u => u.FullName).Select(u => new { u.Id, u.FullName }).ToListAsync(), "Id", "FullName");
        return View();
    }

    public async Task<IActionResult> Details(int id)
    {
        var r = await Db.ApprovalRequests.Include(x => x.Steps).Include(x => x.RequestedBy).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (r == null) return NotFound();
        var canDecide = await _svc.CanDecideAsync(r, User, CurrentUserId);
        if (!canDecide && r.RequestedById != CurrentUserId && !User.SeesAll()) return NotAllowed();
        ViewBag.CanDecide = canDecide;
        var ids = r.Steps.Where(s => s.DecidedById.HasValue).Select(s => s.DecidedById!.Value).Concat(r.Steps.Where(s => s.ApproverUserId.HasValue).Select(s => s.ApproverUserId!.Value)).Distinct().ToList();
        ViewBag.Users = await Db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        ViewBag.EntityUrl = ApprovalService.EntityUrl(r.EntityType, r.EntityId);
        return View(r);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Decide(int id, bool approve, string? comment)
    {
        var error = await _svc.DecideAsync(id, approve, comment, User, CurrentUserId);
        if (error != null) TempData["Error"] = error;
        else TempData["Success"] = approve ? I18n.T("Đã duyệt.") : I18n.T("Đã từ chối đề nghị.");
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id)
    {
        var error = await _svc.CancelAsync(id, User, CurrentUserId);
        if (error != null) TempData["Error"] = error; else TempData["Success"] = I18n.T("Đã rút lại đề nghị.");
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Gửi đề nghị duyệt từ trang chứng từ (hợp đồng / hoá đơn / báo giá)</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Submit(ApprovalKind kind, string entityType, int entityId, string? reason)
    {
        var target = await TargetAsync(kind, entityType, entityId);
        if (target == null) return NotFound();
        var (title, amount, levelAmount, branchId, error) = target.Value;
        if (error != null) { TempData["Error"] = error; return Redirect(ApprovalService.EntityUrl(entityType, entityId)); }
        if (string.IsNullOrWhiteSpace(reason)) { TempData["Error"] = I18n.T("Vui lòng nhập lý do / giải trình cho người duyệt."); return Redirect(ApprovalService.EntityUrl(entityType, entityId)); }
        var (r, err) = await _svc.SubmitAsync(kind, entityType, entityId, title, amount, levelAmount, branchId, reason, CurrentUserId);
        if (r == null) TempData["Error"] = err;
        else TempData["Success"] = I18n.T("Đã gửi đề nghị duyệt ({0} cấp).", r.Steps.Count);
        return Redirect(ApprovalService.EntityUrl(entityType, entityId));
    }

    /// <summary>Thông tin chứng từ cần duyệt (tính lại phía máy chủ, không tin số tiền gửi lên)</summary>
    private async Task<(string Title, decimal Amount, decimal LevelAmount, int BranchId, string? Error)?> TargetAsync(ApprovalKind kind, string type, int id)
    {
        switch (kind, type)
        {
            case (ApprovalKind.Contract, nameof(Contract)):
            {
                var c = await Db.Contracts.Include(x => x.Customer).FirstOrDefaultAsync(x => x.Id == id);
                if (c == null) return null;
                if (!User.CanAccess(c)) return ("", 0, 0, 0, I18n.T("Bạn không có quyền với hợp đồng này."));
                if (c.Status != ContractStatus.Draft) return ("", 0, 0, 0, I18n.T("Chỉ gửi duyệt hợp đồng ở trạng thái Nháp."));
                return (I18n.T("Ký hợp đồng {0} – {1}", c.Number, c.Customer?.Name ?? ""), c.Total, c.Total, c.BranchId, null);
            }
            case (ApprovalKind.CreditOverride, nameof(Invoice)):
            {
                var inv = await Db.Invoices.Include(x => x.Customer).FirstOrDefaultAsync(x => x.Id == id);
                if (inv == null) return null;
                if (!User.CanAccess(inv)) return ("", 0, 0, 0, I18n.T("Bạn không có quyền với hoá đơn này."));
                if (inv.Status != InvoiceStatus.Draft || inv.CustomerId is not int cid) return ("", 0, 0, 0, I18n.T("Chỉ gửi duyệt hoá đơn nháp."));
                var chk = await HttpContext.RequestServices.GetRequiredService<CreditService>().CheckAsync(cid, inv.Total, inv.Id);
                if (!chk.Exceeded) return ("", 0, 0, 0, I18n.T("Khách hàng chưa vượt hạn mức tín dụng."));
                return (I18n.T("Phát hành hoá đơn {0} vượt hạn mức – {1}", inv.FullNumber, inv.Customer?.Name ?? ""), inv.Total, chk.Overrun, inv.BranchId, null);
            }
            case (ApprovalKind.CreditOverride, nameof(Quote)):
            {
                var q = await Db.Quotes.Include(x => x.Customer).FirstOrDefaultAsync(x => x.Id == id);
                if (q == null) return null;
                if (!User.CanAccess(q)) return ("", 0, 0, 0, I18n.T("Bạn không có quyền với báo giá này."));
                if (q.Status is QuoteStatus.Accepted or QuoteStatus.Rejected || q.CustomerId is not int cid) return ("", 0, 0, 0, I18n.T("Báo giá đã chốt."));
                var chk = await HttpContext.RequestServices.GetRequiredService<CreditService>().CheckAsync(cid, q.Total);
                if (!chk.Exceeded) return ("", 0, 0, 0, I18n.T("Khách hàng chưa vượt hạn mức tín dụng."));
                return (I18n.T("Chốt báo giá {0} vượt hạn mức – {1}", q.Number, q.Customer?.Name ?? ""), q.Total, chk.Overrun, q.BranchId, null);
            }
        }
        return null;
    }

    // ================== Uỷ quyền ==================

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delegate(int? fromUserId, int toUserId, DateTime fromDate, DateTime toDate, string? note)
    {
        var from = User.IsInRole(AppRoles.Admin) && fromUserId.HasValue ? fromUserId.Value : CurrentUserId;
        if (toUserId == from || !await Db.Users.AnyAsync(u => u.Id == toUserId && u.IsActive)) { TempData["Error"] = I18n.T("Chọn người nhận uỷ quyền khác người uỷ quyền."); return RedirectToAction(nameof(Index)); }
        if (toDate.Date < fromDate.Date || fromDate.Date < DateTime.Today.AddDays(-1) || (toDate - fromDate).TotalDays > 180) { TempData["Error"] = I18n.T("Khoảng ngày uỷ quyền không hợp lệ (tối đa 180 ngày)."); return RedirectToAction(nameof(Index)); }
        Db.ApprovalDelegations.Add(new ApprovalDelegation { FromUserId = from, ToUserId = toUserId, FromDate = fromDate.Date, ToDate = toDate.Date, Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(300, note.Trim().Length)] });
        HttpContext.RequestServices.GetRequiredService<NotificationService>().Add(toUserId, "approval",
            I18n.T("{0} uỷ quyền duyệt cho bạn từ {1} đến {2}", User.GetFullName(), fromDate.ToString("dd/MM/yyyy"), toDate.ToString("dd/MM/yyyy")), "/Approvals", CurrentUserId, note);
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã uỷ quyền duyệt.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveDelegation(int id)
    {
        var d = await Db.ApprovalDelegations.FirstOrDefaultAsync(x => x.Id == id && (x.FromUserId == CurrentUserId || User.IsInRole(AppRoles.Admin)));
        if (d == null) return NotFound();
        Db.ApprovalDelegations.Remove(d);
        await Db.SaveChangesAsync();
        return RedirectToAction(nameof(Index));
    }

    // ================== Cấu hình ==================

    [Authorize(Roles = AppRoles.ManagerGroup)]
    public async Task<IActionResult> Settings()
    {
        ViewBag.Credit = await _settings.GetAsync<CreditPolicy>(CreditPolicy.Key);
        ViewBag.Users = await Db.Users.Where(u => u.IsActive).OrderBy(u => u.FullName).Select(u => new { u.Id, u.FullName }).ToListAsync();
        return View(await _svc.PolicyAsync());
    }

    [Authorize(Roles = AppRoles.Admin)]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSettings(bool contractEnabled, bool creditEnabled, bool refundEnabled, bool expenseEnabled, bool purchaseEnabled, bool creditBlock, bool creditQuotes,
        string[] kind, decimal[] minAmount, string[] approver, string[] label)
    {
        var policy = new ApprovalPolicy { Contract = new() { Enabled = contractEnabled }, Credit = new() { Enabled = creditEnabled }, Refund = new() { Enabled = refundEnabled }, Expense = new() { Enabled = expenseEnabled }, Purchase = new() { Enabled = purchaseEnabled } };
        for (var i = 0; i < kind.Length; i++)
        {
            var a = i < approver.Length ? approver[i] : "";
            if (string.IsNullOrWhiteSpace(a)) continue;
            var lv = new ApprovalLevelDef { MinAmount = Math.Max(0, i < minAmount.Length ? minAmount[i] : 0), Label = i < label.Length ? label[i]?.Trim() : null };
            if (a.StartsWith("u:") && int.TryParse(a[2..], out var uid)) lv.UserId = uid;
            else if (a is AppRoles.Admin or AppRoles.Manager) lv.Role = a;
            else continue;
            (kind[i] switch { "Contract" => policy.Contract, "Refund" => policy.Refund, "Expense" => policy.Expense, "Purchase" => policy.Purchase, _ => policy.Credit }).Levels.Add(lv);
        }
        foreach (var p in new[] { policy.Contract, policy.Credit, policy.Refund, policy.Expense, policy.Purchase }) p.Levels = p.Levels.OrderBy(l => l.MinAmount).Take(6).ToList();
        if (policy.Contract.Enabled && policy.Contract.Levels.Count == 0 || policy.Credit.Enabled && policy.Credit.Levels.Count == 0)
        {
            TempData["Error"] = I18n.T("Luồng duyệt đang bật cần ít nhất một cấp duyệt.");
            return RedirectToAction(nameof(Settings));
        }
        await _settings.SaveAsync(ApprovalPolicy.Key, policy);
        await _settings.SaveAsync(CreditPolicy.Key, new CreditPolicy { Enabled = creditEnabled, Block = creditBlock, CheckQuotes = creditQuotes });
        TempData["Success"] = I18n.T("Đã lưu cấu hình duyệt.");
        return RedirectToAction(nameof(Settings));
    }

    // ================== Hạn mức tín dụng ==================

    /// <summary>Khách hàng có hạn mức / quá hạn: công nợ, mức dùng hạn mức, số ngày quá hạn</summary>
    [Authorize(Roles = AppRoles.ManagerGroup)]
    public async Task<IActionResult> Credit(bool risky = false)
    {
        var today = DateTime.Today;
        var open = await Db.Invoices.AsNoTracking().Where(i => (i.Status == InvoiceStatus.Issued || i.Status == InvoiceStatus.PartiallyPaid) && i.Total > i.PaidAmount && i.CustomerId != null)
            .Select(i => new { CustomerId = i.CustomerId!.Value, Left = i.Total - i.PaidAmount, i.DueDate }).ToListAsync();
        var byCust = open.GroupBy(i => i.CustomerId).ToDictionary(g => g.Key, g => (Exposure: g.Sum(x => x.Left),
            MaxDays: g.Where(x => x.DueDate.HasValue && x.DueDate.Value.Date < today).Select(x => (today - x.DueDate!.Value.Date).Days).DefaultIfEmpty(0).Max()));
        var ids = byCust.Keys.ToList();
        var customers = await Db.Customers.VisibleTo(User, Db).AsNoTracking().Where(c => c.CreditLimit != null || c.CreditDays != null || ids.Contains(c.Id))
            .Select(c => new { c.Id, c.Code, c.Name, c.CreditLimit, c.CreditDays }).ToListAsync();
        var rows = customers.Select(c =>
        {
            var (exp, days) = byCust.GetValueOrDefault(c.Id);
            var used = c.CreditLimit is > 0 ? exp / c.CreditLimit.Value * 100 : (decimal?)null;
            var over = (c.CreditLimit.HasValue && exp > c.CreditLimit) || (c.CreditDays.HasValue && days > c.CreditDays);
            return new CreditRow(c.Id, c.Code, c.Name, c.CreditLimit, c.CreditDays, exp, days, used, over);
        }).Where(r => r.Limit.HasValue || r.Days.HasValue || r.MaxDays > 30 || !risky)
          .Where(r => !risky || r.Over || r.UsedPercent >= 80)
          .OrderByDescending(r => r.Over).ThenByDescending(r => r.UsedPercent ?? 0).ThenByDescending(r => r.Exposure).Take(500).ToList();
        ViewBag.Risky = risky;
        return View(rows);
    }

    public record CreditRow(int Id, string Code, string Name, decimal? Limit, int? Days, decimal Exposure, int MaxDays, decimal? UsedPercent, bool Over);
}

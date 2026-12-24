using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

/// <summary>Chi phí bán hàng: khai chi phí kèm chứng từ, gửi duyệt nhiều cấp, thanh toán, lợi nhuận theo khách</summary>
public class ExpensesController : CrmControllerBase
{
    private readonly ExpenseService _svc;
    public ExpensesController(CrmDbContext db, ExpenseService svc) : base(db) => _svc = svc;

    /// <summary>Nhân viên thấy phiếu của mình; quản lý thấy tất cả</summary>
    private IQueryable<Expense> Visible() => Db.Expenses.VisibleTo(User);

    public async Task<IActionResult> Index(ExpenseStatus? status, int? ownerId, int? customerId, string? month, int page = 1)
    {
        var list = Visible();
        if (ownerId.HasValue && User.SeesAll()) list = list.Where(e => e.OwnerId == ownerId);
        if (customerId.HasValue) list = list.Where(e => e.CustomerId == customerId);
        DateTime? from = DateTime.TryParse((month ?? "") + "-01", out var m) ? m : null;
        if (from.HasValue) list = list.Where(e => e.ExpenseDate >= from && e.ExpenseDate < from.Value.AddMonths(1));
        ViewBag.Counts = await list.GroupBy(e => e.Status).Select(g => new { g.Key, N = g.Count(), A = g.Sum(e => e.Amount) }).ToDictionaryAsync(x => x.Key, x => (x.N, x.A));
        ViewBag.ByCategory = await list.Where(e => e.Status == ExpenseStatus.Approved || e.Status == ExpenseStatus.Paid)
            .GroupBy(e => e.Category).Select(g => new { g.Key, A = g.Sum(e => e.Amount) }).ToDictionaryAsync(x => x.Key, x => x.A);
        if (status.HasValue) list = list.Where(e => e.Status == status);
        const int size = 30;
        var total = await list.CountAsync();
        var rows = await list.Include(e => e.Owner).Include(e => e.Customer).AsNoTracking().OrderByDescending(e => e.ExpenseDate).ThenByDescending(e => e.Id)
            .Skip((Math.Max(1, page) - 1) * size).Take(size).ToListAsync();
        ViewBag.Status = status; ViewBag.OwnerId = ownerId; ViewBag.CustomerId = customerId; ViewBag.Month = month;
        if (User.SeesAll())
            ViewBag.Owners = new SelectList(await Db.UsersInScope.Where(u => u.IsActive).OrderBy(u => u.FullName).Select(u => new { u.Id, u.FullName }).ToListAsync(), "Id", "FullName", ownerId);
        return View(new PagedList<Expense>(rows, total, Math.Max(1, page), size));
    }

    public async Task<IActionResult> Create(int? customerId, int? opportunityId)
    {
        var e = new Expense { CustomerId = customerId, OpportunityId = opportunityId, OwnerId = CurrentUserId };
        if (opportunityId.HasValue && customerId == null) e.CustomerId = await Db.Opportunities.Where(o => o.Id == opportunityId).Select(o => o.CustomerId).FirstOrDefaultAsync();
        await LoadAsync(e);
        return View("Form", e);
    }

    public async Task<IActionResult> Edit(int id)
    {
        var e = await Visible().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (e == null) return NotFound();
        if (!e.IsEditable) { TempData["Error"] = I18n.T("Phiếu chi phí đã gửi duyệt – rút lại đề nghị để sửa."); return RedirectToAction(nameof(Details), new { id }); }
        await LoadAsync(e);
        return View("Form", e);
    }

    private async Task LoadAsync(Expense e)
    {
        ViewBag.Customers = new SelectList(await Db.Customers.VisibleTo(User, Db).Where(c => c.AnonymizedAt == null && c.Type != CustomerType.Inactive || c.Id == e.CustomerId)
            .OrderBy(c => c.Name).Select(c => new { c.Id, Name = c.Code + " – " + c.Name }).ToListAsync(), "Id", "Name", e.CustomerId);
        ViewBag.Opportunities = new SelectList(await Db.Opportunities.VisibleTo(User).Where(o => (o.Stage != OpportunityStage.ClosedWon && o.Stage != OpportunityStage.ClosedLost) || o.Id == e.OpportunityId)
            .OrderByDescending(o => o.Id).Take(300).Select(o => new { o.Id, Name = o.Name + (o.Customer != null ? " – " + o.Customer.Name : "") }).ToListAsync(), "Id", "Name", e.OpportunityId);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(Expense model, bool submit = false)
    {
        ModelState.Remove(nameof(model.Number));
        if (model.ExpenseDate.Date > DateTime.Today) ModelState.AddModelError(nameof(model.ExpenseDate), I18n.T("Ngày chi không được ở tương lai."));
        if (model.CustomerId.HasValue && !await Db.Customers.VisibleTo(User, Db).AnyAsync(c => c.Id == model.CustomerId)) ModelState.AddModelError(nameof(model.CustomerId), I18n.T("Không tìm thấy khách hàng."));
        if (model.OpportunityId.HasValue && !await Db.Opportunities.VisibleTo(User).AnyAsync(o => o.Id == model.OpportunityId)) ModelState.AddModelError(nameof(model.OpportunityId), I18n.T("Không tìm thấy cơ hội."));
        if (!ModelState.IsValid) { await LoadAsync(model); return View("Form", model); }
        Expense e;
        if (model.Id == 0)
        {
            e = new Expense { Number = await _svc.NextNumberAsync(), OwnerId = CurrentUserId, CreatedAt = DateTime.Now };
            Db.Expenses.Add(e);
        }
        else
        {
            e = await Visible().FirstOrDefaultAsync(x => x.Id == model.Id) ?? throw new InvalidOperationException();
            if (!e.IsEditable) { TempData["Error"] = I18n.T("Phiếu chi phí đã gửi duyệt – rút lại đề nghị để sửa."); return RedirectToAction(nameof(Details), new { id = e.Id }); }
        }
        e.ExpenseDate = model.ExpenseDate.Date; e.Category = model.Category; e.Amount = Math.Round(model.Amount, 0); e.Description = model.Description.Trim();
        e.CustomerId = model.CustomerId; e.OpportunityId = model.OpportunityId;
        if (e.OpportunityId.HasValue && e.CustomerId == null) e.CustomerId = await Db.Opportunities.Where(o => o.Id == e.OpportunityId).Select(o => o.CustomerId).FirstOrDefaultAsync();
        await Db.SaveChangesAsync();
        if (submit)
        {
            var err = await _svc.SubmitAsync(e, CurrentUserId);
            if (err != null) TempData["Error"] = err;
            else TempData["Success"] = e.Status == ExpenseStatus.Approved ? I18n.T("Đã lưu và duyệt phiếu chi phí {0}.", e.Number) : I18n.T("Đã gửi duyệt phiếu chi phí {0}.", e.Number);
        }
        else TempData["Success"] = I18n.T("Đã lưu phiếu chi phí {0} (nháp) – đính kèm ảnh hoá đơn rồi gửi duyệt.", e.Number);
        return RedirectToAction(nameof(Details), new { id = e.Id });
    }

    public async Task<IActionResult> Details(int id)
    {
        var e = await Visible().Include(x => x.Owner).Include(x => x.Customer).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (e == null) return NotFound();
        ViewBag.Opportunity = e.OpportunityId.HasValue ? await Db.Opportunities.Where(o => o.Id == e.OpportunityId).Select(o => o.Name).FirstOrDefaultAsync() : null;
        ViewBag.Request = await HttpContext.RequestServices.GetRequiredService<ApprovalService>().LatestAsync(ApprovalKind.Expense, nameof(Expense), id);
        ViewBag.PaidBy = e.PaidById.HasValue ? await Db.Users.Where(u => u.Id == e.PaidById).Select(u => u.FullName).FirstOrDefaultAsync() : null;
        return View(e);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Submit(int id)
    {
        var e = await Visible().FirstOrDefaultAsync(x => x.Id == id);
        if (e == null) return NotFound();
        if (e.OwnerId != CurrentUserId && !User.SeesAll()) return NotAllowed();
        var err = await _svc.SubmitAsync(e, CurrentUserId);
        if (err != null) TempData["Error"] = err;
        else TempData["Success"] = e.Status == ExpenseStatus.Approved ? I18n.T("Phiếu chi phí {0} được duyệt ngay (không cần cấp duyệt).", e.Number) : I18n.T("Đã gửi duyệt phiếu chi phí {0}.", e.Number);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var e = await Visible().FirstOrDefaultAsync(x => x.Id == id);
        if (e == null) return NotFound();
        if (!e.IsEditable) { TempData["Error"] = I18n.T("Chỉ xoá được phiếu nháp hoặc bị từ chối."); return RedirectToAction(nameof(Details), new { id }); }
        Db.Attachments.RemoveRange(await Db.Attachments.Where(a => a.TargetType == AttachmentTarget.Expense && a.TargetId == id).ToListAsync());
        Db.Expenses.Remove(e);
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã xoá phiếu chi phí {0}.", e.Number);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Ghi đã thanh toán cho người chi – chỉ quản lý (kế toán)</summary>
    [Authorize(Roles = AppRoles.ManagerGroup)]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkPaid(int id, DateTime? paidAt)
    {
        var e = await Db.Expenses.FirstOrDefaultAsync(x => x.Id == id);
        if (e == null) return NotFound();
        var err = await _svc.MarkPaidAsync(e, paidAt, CurrentUserId);
        if (err != null) TempData["Error"] = err; else TempData["Success"] = I18n.T("Đã ghi thanh toán chi phí {0}.", e.Number);
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Lợi nhuận theo khách: doanh thu − giá vốn − chi phí bán hàng trong kỳ</summary>
    public async Task<IActionResult> Profit(DateTime? from, DateTime? to)
    {
        var f = (from ?? new DateTime(DateTime.Today.Year, 1, 1)).Date;
        var t = (to ?? DateTime.Today).Date;
        ViewBag.From = f; ViewBag.To = t;
        return View(await _svc.ProfitAsync(Db.Customers.VisibleTo(User, Db), f, t));
    }
}

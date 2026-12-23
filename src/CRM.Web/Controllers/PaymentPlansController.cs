using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

/// <summary>Lịch thanh toán tự động của hợp đồng và trang tổng quan lịch thu tiền (sắp đến hạn, quá hạn, chưa lập hoá đơn)</summary>
public class PaymentPlansController : CrmControllerBase
{
    private readonly PaymentPlanService _svc;
    public PaymentPlansController(CrmDbContext db, PaymentPlanService svc) : base(db) => _svc = svc;

    public record Row(PaymentScheduleItem Item, Contract Contract, string? Customer, Invoice? Invoice, ItemState State);

    public async Task<IActionResult> Index(string tab = "upcoming", int? ownerId = null)
    {
        var today = DateTime.Today;
        var contracts = Db.Contracts.VisibleTo(User, Db);
        if (ownerId.HasValue && User.SeesAll()) contracts = contracts.Where(c => c.OwnerId == ownerId);
        var ids = contracts.Select(c => c.Id);
        var items = await Db.PaymentScheduleItems.AsNoTracking().Include(i => i.Plan)
            .Where(i => ids.Contains(i.ContractId) && !i.Skipped && i.Plan!.IsActive).ToListAsync();
        var cmap = await contracts.Where(c => items.Select(i => i.ContractId).Distinct().Contains(c.Id)).Include(c => c.Customer).AsNoTracking().ToDictionaryAsync(c => c.Id);
        var invIds = items.Where(i => i.InvoiceId.HasValue).Select(i => i.InvoiceId!.Value).ToList();
        var invs = await Db.Invoices.AsNoTracking().Where(i => invIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var rows = items.Where(i => cmap.ContainsKey(i.ContractId)).Select(i =>
        {
            var inv = i.InvoiceId.HasValue ? invs.GetValueOrDefault(i.InvoiceId.Value) : null;
            var c = cmap[i.ContractId];
            return new Row(i, c, c.Customer?.Name, inv, PaymentPlanService.StateOf(i, inv, today));
        }).Where(r => r.Contract.Status == ContractStatus.Active).ToList();

        // Chỉ số tổng quan
        decimal Due(Row r) => r.Invoice?.Outstanding ?? r.Item.Amount;
        var overdue = rows.Where(r => r.State.Key == "overdue").ToList();
        var week = rows.Where(r => r.State.Key is "waiting" or "partial" && r.Item.DueDate.Date <= today.AddDays(7)).ToList();
        var toBill = rows.Where(r => r.State.Key is "due-bill" or "draft").ToList();
        var monthStart = new DateTime(today.Year, today.Month, 1);
        ViewBag.Overdue = (overdue.Count, overdue.Sum(Due));
        ViewBag.Week = (week.Count, week.Sum(Due));
        ViewBag.ToBill = (toBill.Count, toBill.Sum(r => r.Item.Amount));
        ViewBag.PlanCount = rows.Select(r => r.Contract.Id).Distinct().Count();
        ViewBag.PaidMonth = await Db.Payments.VisibleTo(User, Db).Where(p => p.PaymentDate >= monthStart && p.InvoiceId != null && invIds.Contains(p.InvoiceId.Value)).SumAsync(p => (decimal?)p.Amount) ?? 0;
        var list = tab switch
        {
            "overdue" => overdue,
            "billing" => toBill,
            "all" => rows.Where(r => r.State.Key != "paid").ToList(),
            _ => rows.Where(r => r.State.Key is "waiting" or "partial" or "overdue" or "due-bill" or "draft" || (r.State.Key == "future" && r.Item.BillingDate.Date <= today.AddDays(14))).ToList()
        };
        ViewBag.Rows = list.OrderBy(r => r.Item.DueDate).ThenBy(r => r.Contract.Number).Take(300).ToList();
        ViewBag.Tab = tab; ViewBag.OwnerId = ownerId;
        if (User.SeesAll())
            ViewBag.Owners = new SelectList(await Db.UsersInScope.Where(u => u.IsActive).OrderBy(u => u.FullName).Select(u => new { u.Id, u.FullName }).ToListAsync(), "Id", "FullName", ownerId);
        return View();
    }

    private async Task<Contract?> ContractAsync(int id, bool edit)
    {
        var c = await Db.Contracts.FirstOrDefaultAsync(x => x.Id == id);
        if (c == null) return null;
        return await CanAccessAsync(c, edit) ? c : null;
    }

    private IActionResult Back(int contractId) => RedirectToAction("Details", "Contracts", new { id = contractId });

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(int contractId, ContractPaymentPlan model)
    {
        var c = await ContractAsync(contractId, true);
        if (c == null) return NotFound();
        if (await Db.ContractPaymentPlans.AnyAsync(p => p.ContractId == contractId)) { TempData["Error"] = I18n.T("Hợp đồng đã có lịch thanh toán."); return Back(contractId); }
        if (c.SubTotal <= 0) { TempData["Error"] = I18n.T("Hợp đồng chưa có giá trị để chia kỳ thanh toán."); return Back(contractId); }
        ModelState.Clear();
        if (!TryValidateModel(model) && ModelState.ErrorCount > 0) { TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage)); return Back(contractId); }
        var plan = new ContractPaymentPlan
        {
            ContractId = contractId, IsActive = true, Periods = model.Periods, CycleMonths = model.CycleMonths, FirstBillingDate = model.FirstBillingDate.Date, InvoiceLeadDays = model.InvoiceLeadDays,
            DueDays = model.DueDays, InvoiceMode = model.InvoiceMode, SendRequest = model.SendRequest, RemindBeforeDays = model.RemindBeforeDays, RemindOverdue = model.RemindOverdue,
            ReceiptMode = model.ReceiptMode, AutoReceiptMethod = model.AutoReceiptMethod, SendReceipt = model.SendReceipt, CreatedById = CurrentUserId, CreatedAt = DateTime.Now
        };
        foreach (var i in PaymentPlanService.BuildItems(c, plan)) plan.Items.Add(i);
        Db.ContractPaymentPlans.Add(plan);
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã tạo lịch {0} kỳ thanh toán cho hợp đồng {1}.", plan.Periods, c.Number)
            + (c.Status == ContractStatus.Active ? "" : " " + I18n.T("Lịch sẽ chạy khi hợp đồng có hiệu lực (đang thực hiện)."));
        return Back(contractId);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(int planId, ContractPaymentPlan model)
    {
        var plan = await Db.ContractPaymentPlans.FirstOrDefaultAsync(p => p.Id == planId);
        if (plan == null || await ContractAsync(plan.ContractId, true) == null) return NotFound();
        plan.InvoiceMode = model.InvoiceMode; plan.SendRequest = model.SendRequest; plan.RemindBeforeDays = Math.Clamp(model.RemindBeforeDays, 0, 60); plan.RemindOverdue = model.RemindOverdue;
        plan.ReceiptMode = model.ReceiptMode; plan.AutoReceiptMethod = model.AutoReceiptMethod; plan.SendReceipt = model.SendReceipt; plan.UpdatedAt = DateTime.Now;
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã cập nhật cấu hình lịch thanh toán.");
        return Back(plan.ContractId);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Toggle(int planId)
    {
        var plan = await Db.ContractPaymentPlans.FirstOrDefaultAsync(p => p.Id == planId);
        if (plan == null || await ContractAsync(plan.ContractId, true) == null) return NotFound();
        plan.IsActive = !plan.IsActive; plan.UpdatedAt = DateTime.Now;
        await Db.SaveChangesAsync();
        TempData["Success"] = plan.IsActive ? I18n.T("Đã bật lại lịch thanh toán tự động.") : I18n.T("Đã tạm dừng lịch thanh toán tự động.");
        return Back(plan.ContractId);
    }

    /// <summary>Chia lại số tiền các kỳ chưa lập hoá đơn theo giá trị hợp đồng hiện tại</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Rebalance(int planId)
    {
        var plan = await Db.ContractPaymentPlans.FirstOrDefaultAsync(p => p.Id == planId);
        var c = plan == null ? null : await ContractAsync(plan.ContractId, true);
        if (plan == null || c == null) return NotFound();
        var n = await _svc.RedistributeAsync(plan, c);
        TempData["Success"] = I18n.T("Đã chia lại số tiền cho {0} kỳ chưa lập hoá đơn.", n);
        return Back(plan.ContractId);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeletePlan(int planId)
    {
        var plan = await Db.ContractPaymentPlans.Include(p => p.Items).FirstOrDefaultAsync(p => p.Id == planId);
        if (plan == null || await ContractAsync(plan.ContractId, true) == null) return NotFound();
        if (plan.Items.Any(i => i.InvoiceId.HasValue)) { TempData["Error"] = I18n.T("Đã có hoá đơn theo lịch – hãy tạm dừng thay vì xóa lịch."); return Back(plan.ContractId); }
        Db.PaymentScheduleItems.RemoveRange(plan.Items);
        Db.ContractPaymentPlans.Remove(plan);
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã xóa lịch thanh toán.");
        return Back(plan.ContractId);
    }

    /// <summary>Chạy ngay lịch của hợp đồng (không chờ tác vụ hằng giờ)</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Run(int contractId)
    {
        var c = await ContractAsync(contractId, true);
        if (c == null) return NotFound();
        if (c.Status != ContractStatus.Active) { TempData["Error"] = I18n.T("Lịch chỉ chạy khi hợp đồng đang thực hiện."); return Back(contractId); }
        var r = await _svc.RunAsync(contractId);
        TempData["Success"] = r.Total == 0 ? I18n.T("Chưa có việc đến hạn xử lý.")
            : I18n.T("Đã xử lý: {0} hoá đơn, {1} đề nghị thanh toán, {2} nhắc trước hạn, {3} nhắc quá hạn, {4} phiếu thu tự ghi.", r.Invoices, r.Requests, r.Reminders, r.Overdue, r.Receipts);
        return Back(contractId);
    }

    private async Task<PaymentScheduleItem?> ItemAsync(int id)
    {
        var item = await Db.PaymentScheduleItems.FirstOrDefaultAsync(i => i.Id == id);
        return item != null && await ContractAsync(item.ContractId, true) != null ? item : null;
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> InvoiceItem(int itemId)
    {
        var item = await ItemAsync(itemId);
        if (item == null) return NotFound();
        var plan = await Db.ContractPaymentPlans.FirstAsync(p => p.Id == item.PlanId);
        var c = await Db.Contracts.FirstAsync(x => x.Id == item.ContractId);
        if (item.InvoiceId.HasValue && await Db.Invoices.AnyAsync(i => i.Id == item.InvoiceId)) { TempData["Error"] = I18n.T("Kỳ này đã có hoá đơn."); return Back(c.Id); }
        var inv = await _svc.CreateInvoiceAsync(plan, c, item);
        TempData["Success"] = I18n.T("Đã lập hoá đơn {0} cho kỳ {1}/{2}.", inv.FullNumber, item.Seq, plan.Periods);
        return RedirectToAction("Details", "Invoices", new { id = inv.Id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SendItem(int itemId)
    {
        var item = await ItemAsync(itemId);
        if (item == null) return NotFound();
        var ok = await _svc.SendRequestNowAsync(item);
        TempData[ok ? "Success" : "Error"] = ok ? I18n.T("Đã đưa email đề nghị thanh toán vào hàng đợi gửi.") : I18n.T("Chưa gửi được: hoá đơn chưa phát hành hoặc khách hàng chưa có email.");
        return Back(item.ContractId);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SkipItem(int itemId, bool skip = true)
    {
        var item = await ItemAsync(itemId);
        if (item == null) return NotFound();
        if (skip && item.InvoiceId.HasValue) { TempData["Error"] = I18n.T("Kỳ đã có hoá đơn, không bỏ qua được."); return Back(item.ContractId); }
        item.Skipped = skip;
        await Db.SaveChangesAsync();
        return Back(item.ContractId);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> EditItem(int itemId, DateTime billingDate, DateTime dueDate, decimal amount)
    {
        var item = await ItemAsync(itemId);
        if (item == null) return NotFound();
        if (item.InvoiceId.HasValue) { TempData["Error"] = I18n.T("Kỳ đã có hoá đơn, không sửa được."); return Back(item.ContractId); }
        if (amount < 0 || dueDate < billingDate) { TempData["Error"] = I18n.T("Số tiền không âm và hạn thanh toán phải sau ngày lập hoá đơn."); return Back(item.ContractId); }
        item.BillingDate = billingDate.Date; item.DueDate = dueDate.Date; item.Amount = Math.Round(amount, 0);
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã sửa kỳ {0}.", item.Seq);
        return Back(item.ContractId);
    }
}

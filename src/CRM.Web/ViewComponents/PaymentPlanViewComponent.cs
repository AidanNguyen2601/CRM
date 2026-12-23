using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.ViewComponents;

public class PaymentPlanModel
{
    public Contract Contract { get; set; } = null!;
    public ContractPaymentPlan? Plan { get; set; }
    public List<(PaymentScheduleItem Item, Invoice? Invoice, ItemState State, List<Payment> Payments)> Rows { get; set; } = new();
    public ContractPaymentPlan Defaults { get; set; } = new();
    public bool CanEdit { get; set; }
}

/// <summary>Khối "Lịch thanh toán tự động" trên trang hợp đồng: @await Component.InvokeAsync("PaymentPlan", new { contractId = c.Id })</summary>
public class PaymentPlanViewComponent : ViewComponent
{
    private readonly CrmDbContext _db;
    public PaymentPlanViewComponent(CrmDbContext db) => _db = db;

    public async Task<IViewComponentResult> InvokeAsync(int contractId)
    {
        var c = await _db.Contracts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == contractId);
        if (c == null) return Content(string.Empty);
        var plan = await _db.ContractPaymentPlans.AsNoTracking().Include(p => p.Items).FirstOrDefaultAsync(p => p.ContractId == contractId);
        var model = new PaymentPlanModel { Contract = c, Plan = plan, CanEdit = UserClaimsPrincipal.CanAccess(c) };
        if (plan != null)
        {
            var ids = plan.Items.Where(i => i.InvoiceId.HasValue).Select(i => i.InvoiceId!.Value).ToList();
            var invs = await _db.Invoices.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
            var pays = (await _db.Payments.AsNoTracking().Where(p => p.InvoiceId != null && ids.Contains(p.InvoiceId.Value)).OrderBy(p => p.PaymentDate).ToListAsync()).GroupBy(p => p.InvoiceId!.Value).ToDictionary(g => g.Key, g => g.ToList());
            var today = DateTime.Today;
            foreach (var i in plan.Items.OrderBy(i => i.Seq))
            {
                var inv = i.InvoiceId.HasValue ? invs.GetValueOrDefault(i.InvoiceId.Value) : null;
                model.Rows.Add((i, inv, PaymentPlanService.StateOf(i, inv, today), inv != null ? pays.GetValueOrDefault(inv.Id) ?? new() : new()));
            }
        }
        else
        {
            model.Defaults = new ContractPaymentPlan { CycleMonths = 1, Periods = PaymentPlanService.SuggestPeriods(c, 1), FirstBillingDate = c.StartDate?.Date ?? DateTime.Today };
        }
        return View(model);
    }
}

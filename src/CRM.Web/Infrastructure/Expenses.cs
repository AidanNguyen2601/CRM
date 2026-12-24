using CRM.Web.Data;
using CRM.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Infrastructure;

/// <summary>Lợi nhuận theo khách: doanh thu (hoá đơn trước thuế) − giá vốn (theo giá vốn sản phẩm) − chi phí bán hàng đã duyệt</summary>
public record CustomerProfitRow(int CustomerId, string Name, string? Owner, decimal Revenue, decimal Cost, decimal Expense)
{
    public decimal Profit => Revenue - Cost - Expense;
    public decimal? ExpenseRatio => Revenue > 0 ? Expense / Revenue * 100 : null;
}

/// <summary>Chi phí bán hàng: đánh số, gửi duyệt qua luồng nhiều cấp, thanh toán, lợi nhuận theo khách</summary>
public class ExpenseService
{
    private readonly CrmDbContext _db;
    private readonly ApprovalService _approvals;
    private readonly NotificationService _notify;
    public ExpenseService(CrmDbContext db, ApprovalService approvals, NotificationService notify) { _db = db; _approvals = approvals; _notify = notify; }

    public async Task<string> NextNumberAsync()
    {
        var p = $"CP-{DateTime.Today:yyyy}-";
        var n = await _db.Expenses.CountAsync(x => x.Number.StartsWith(p)) + 1;
        string no;
        do no = $"{p}{n++:0000}"; while (await _db.Expenses.AnyAsync(x => x.Number == no) || _db.Expenses.Local.Any(x => x.Number == no));
        return no;
    }

    /// <summary>Gửi duyệt: theo chính sách duyệt chi phí; không có cấp nào phù hợp thì duyệt ngay. Trả về lỗi nếu không gửi được.</summary>
    public async Task<string?> SubmitAsync(Expense e, int userId)
    {
        if (!e.IsEditable) return I18n.T("Phiếu chi phí đã gửi duyệt hoặc đã xử lý.");
        e.Status = ExpenseStatus.Submitted; e.SubmittedAt = DateTime.Now; e.RejectReason = null; e.DecidedAt = null;
        await _db.SaveChangesAsync();
        var policy = await _approvals.PolicyAsync();
        if (policy.LevelsFor(ApprovalKind.Expense, e.Amount).Count == 0)
        {
            e.Status = ExpenseStatus.Approved; e.DecidedAt = DateTime.Now;
            await _db.SaveChangesAsync();
            return null;
        }
        var branch = await _db.Users.Where(u => u.Id == e.OwnerId).Select(u => u.BranchId).FirstOrDefaultAsync();
        var customer = e.CustomerId.HasValue ? await _db.Customers.IgnoreQueryFilters().Where(c => c.Id == e.CustomerId).Select(c => c.Name).FirstOrDefaultAsync() : null;
        var title = I18n.T("Chi phí {0} – {1}", e.Number, e.Category.GetDisplayName()) + (customer != null ? " – " + customer : "");
        var (_, err) = await _approvals.SubmitAsync(ApprovalKind.Expense, nameof(Expense), e.Id, title, e.Amount, e.Amount, branch, e.Description, userId);
        if (err != null)
        {
            e.Status = ExpenseStatus.Draft; e.SubmittedAt = null;
            await _db.SaveChangesAsync();
        }
        return err;
    }

    /// <summary>Ghi đã thanh toán (hoàn tiền cho người chi) – phiếu phải đã duyệt</summary>
    public async Task<string?> MarkPaidAsync(Expense e, DateTime? paidAt, int userId)
    {
        if (e.Status != ExpenseStatus.Approved) return I18n.T("Chỉ thanh toán phiếu chi phí đã duyệt.");
        e.Status = ExpenseStatus.Paid; e.PaidAt = (paidAt ?? DateTime.Today).Date; e.PaidById = userId;
        _notify.Add(e.OwnerId, "approval", I18n.T("Đã thanh toán chi phí {0}: {1} đ", e.Number, e.Amount.ToMoney()), $"/Expenses/Details/{e.Id}", userId);
        await _db.SaveChangesAsync();
        return null;
    }

    /// <summary>Lợi nhuận theo khách trong kỳ (khách đã lọc quyền xem): chỉ khách có doanh thu hoặc chi phí</summary>
    public async Task<List<CustomerProfitRow>> ProfitAsync(IQueryable<Customer> customers, DateTime from, DateTime to)
    {
        var ids = customers.Select(c => c.Id);
        var end = to.Date.AddDays(1);
        var invoices = _db.Invoices.IgnoreQueryFilters().Where(i => i.CustomerId != null && ids.Contains(i.CustomerId.Value)
            && i.Status != InvoiceStatus.Draft && i.Status != InvoiceStatus.Cancelled && i.InvoiceDate >= from.Date && i.InvoiceDate < end);
        var revenue = await invoices.GroupBy(i => i.CustomerId!.Value).Select(g => new { g.Key, R = g.Sum(i => i.SubTotal - i.VoucherDiscount) }).ToDictionaryAsync(x => x.Key, x => x.R);
        var cost = await _db.InvoiceLines.Where(l => l.ProductId != null && invoices.Select(i => i.Id).Contains(l.InvoiceId))
            .Join(_db.Products, l => l.ProductId, p => p.Id, (l, p) => new { l.Invoice!.CustomerId, C = l.Quantity * (l.UnitCost ?? p.CostPrice) })
            .GroupBy(x => x.CustomerId!.Value).Select(g => new { g.Key, C = g.Sum(x => x.C) }).ToDictionaryAsync(x => x.Key, x => x.C);
        var expense = await _db.Expenses.Where(e => e.CustomerId != null && ids.Contains(e.CustomerId.Value) && (e.Status == ExpenseStatus.Approved || e.Status == ExpenseStatus.Paid)
                && e.ExpenseDate >= from.Date && e.ExpenseDate < end)
            .GroupBy(e => e.CustomerId!.Value).Select(g => new { g.Key, E = g.Sum(e => e.Amount) }).ToDictionaryAsync(x => x.Key, x => x.E);
        var all = revenue.Keys.Concat(expense.Keys).Distinct().ToList();
        var info = await _db.Customers.IgnoreQueryFilters().Where(c => all.Contains(c.Id)).Select(c => new { c.Id, c.Name, Owner = c.Owner != null ? c.Owner.FullName : null }).ToDictionaryAsync(c => c.Id);
        return all.Where(info.ContainsKey).Select(id => new CustomerProfitRow(id, info[id].Name, info[id].Owner, revenue.GetValueOrDefault(id), Math.Round(cost.GetValueOrDefault(id), 0), expense.GetValueOrDefault(id)))
            .OrderByDescending(r => r.Expense).ThenByDescending(r => r.Revenue).ToList();
    }
}

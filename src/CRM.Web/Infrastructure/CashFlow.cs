using CRM.Web.Data;
using CRM.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Infrastructure;

/// <summary>Khoản chi cố định hàng tháng (lương, thuê văn phòng…)</summary>
public class CashFixedCost
{
    public string? Name { get; set; }
    public decimal Amount { get; set; }
    /// <summary>Ngày chi trong tháng (1–28)</summary>
    public int Day { get; set; } = 5;
}

/// <summary>Khoản thu / chi khác nhập tay (vay, trả nợ vay, nộp thuế, vốn góp…)</summary>
public class CashManualItem
{
    public string? Name { get; set; }
    public decimal Amount { get; set; }
    public DateTime Date { get; set; } = DateTime.Today;
    public bool IsInflow { get; set; }
}

public class CashFlowSettings
{
    public const string Key = "cashflow";
    /// <summary>Số dư tiền (tiền mặt + ngân hàng) tại ngày AsOf</summary>
    public decimal CashBalance { get; set; }
    public DateTime? AsOf { get; set; }
    /// <summary>Tỷ lệ ước thu được nợ quá hạn trong kỳ đầu (%)</summary>
    public int OverdueCollectPct { get; set; } = 50;
    public bool IncludeOrders { get; set; } = true;
    public bool IncludePipeline { get; set; }
    /// <summary>Báo quản lý khi số dư dự báo âm trong AlertWeeks tuần tới</summary>
    public bool AlertEnabled { get; set; } = true;
    public int AlertWeeks { get; set; } = 4;
    public List<CashFixedCost> FixedCosts { get; set; } = new();
    public List<CashManualItem> Manual { get; set; } = new();
}

/// <summary>Một khoản tiền dự kiến thu / chi</summary>
public record CashItem(string Category, DateTime Date, decimal Amount, string Label, string? Party, string? Url);

public record CashPeriod(DateTime From, DateTime To, string Label);

public class CashForecast
{
    public required CashFlowSettings Settings { get; init; }
    public bool Monthly { get; init; }
    /// <summary>Số dư hôm nay (số dư nhập + thu − chi thực tế từ ngày nhập đến hôm nay)</summary>
    public decimal Opening { get; init; }
    public decimal RolledIn { get; init; }
    public decimal RolledOut { get; init; }
    public List<CashPeriod> Periods { get; } = new();
    public List<CashItem> Items { get; } = new();

    public int PeriodOf(DateTime d)
    {
        for (var i = 0; i < Periods.Count; i++) if (d.Date <= Periods[i].To) return i;
        return -1;
    }

    public decimal Sum(string category, int period) => Items.Where(x => x.Category == category && PeriodOf(x.Date) == period).Sum(x => x.Amount);
    public decimal In(int period) => CashFlowService.Inflows.Sum(c => Sum(c.Key, period));
    public decimal Out(int period) => CashFlowService.Outflows.Sum(c => Sum(c.Key, period));
    public decimal Closing(int period) => Opening + Enumerable.Range(0, period + 1).Sum(i => In(i) - Out(i));
    public int FirstNegative => Enumerable.Range(0, Periods.Count).FirstOrDefault(i => Closing(i) < 0, -1);
}

/// <summary>
/// Dự báo dòng tiền theo tuần (13 tuần) hoặc tháng (6 tháng): tiền vào từ công nợ phải thu, lịch thu / đợt thanh toán hợp đồng, đơn hàng chưa lập hoá đơn,
/// (tuỳ chọn) cơ hội theo xác suất; tiền ra cho nhà cung cấp, chi phí / hoàn tiền đã duyệt, chi cố định và khoản nhập tay. Khoản quá hạn dồn vào kỳ đầu.
/// </summary>
public class CashFlowService
{
    public static readonly (string Key, string Label)[] Inflows =
    {
        ("overdue", "Nợ quá hạn (ước thu)"), ("invoices", "Hoá đơn đến hạn"), ("schedule", "Lịch thu theo hợp đồng"), ("milestones", "Đợt thanh toán hợp đồng"),
        ("orders", "Đơn hàng chưa lập hoá đơn"), ("pipeline", "Cơ hội (theo xác suất)"), ("manual-in", "Khoản thu khác")
    };
    public static readonly (string Key, string Label)[] Outflows =
    {
        ("payables", "Trả nhà cung cấp (hàng đã nhận)"), ("incoming", "Trả nhà cung cấp (đơn đang về)"), ("expenses", "Chi phí bán hàng đã duyệt"),
        ("refunds", "Hoàn tiền khách đã duyệt"), ("fixed", "Chi cố định"), ("manual-out", "Khoản chi khác")
    };

    private readonly CrmDbContext _db;
    private readonly SettingsStore _settings;
    private readonly NotificationService _notify;
    public CashFlowService(CrmDbContext db, SettingsStore settings, NotificationService notify) { _db = db; _settings = settings; _notify = notify; }

    public Task<CashFlowSettings> SettingsAsync() => _settings.GetAsync<CashFlowSettings>(CashFlowSettings.Key);

    public async Task<CashForecast> BuildAsync(bool monthly)
    {
        var s = await SettingsAsync();
        var today = DateTime.Today;

        // ---- Số dư hôm nay: số dư nhập tay + thu − chi thực tế từ ngày nhập ----
        decimal rolledIn = 0, rolledOut = 0;
        if (s.AsOf is DateTime asOf && asOf.Date < today)
        {
            var from = asOf.Date.AddDays(1); var to = today.AddDays(1);
            rolledIn = await _db.Payments.IgnoreQueryFilters().Where(p => p.PaymentDate >= from && p.PaymentDate < to).SumAsync(p => (decimal?)p.Amount) ?? 0;
            rolledOut = (await _db.SupplierPayments.Where(p => p.PaymentDate >= from && p.PaymentDate < to).SumAsync(p => (decimal?)p.Amount) ?? 0)
                        + (await _db.Expenses.Where(e => e.Status == ExpenseStatus.Paid && e.PaidAt >= from && e.PaidAt < to).SumAsync(e => (decimal?)e.Amount) ?? 0)
                        + (await _db.Refunds.Where(r => r.Status == RefundStatus.Paid && r.PaidAt >= from && r.PaidAt < to).SumAsync(r => (decimal?)r.Amount) ?? 0);
            foreach (var d in DaysBetween(from, today)) rolledOut += s.FixedCosts.Where(f => f.Amount > 0 && Math.Clamp(f.Day, 1, 28) == d.Day).Sum(f => f.Amount);
            rolledIn += s.Manual.Where(m => m.IsInflow && m.Date.Date >= from && m.Date.Date <= today).Sum(m => m.Amount);
            rolledOut += s.Manual.Where(m => !m.IsInflow && m.Date.Date >= from && m.Date.Date <= today).Sum(m => m.Amount);
        }
        var f = new CashForecast { Settings = s, Monthly = monthly, Opening = s.CashBalance + rolledIn - rolledOut, RolledIn = rolledIn, RolledOut = rolledOut };

        // ---- Kỳ: 13 tuần từ thứ Hai tuần này, hoặc 6 tháng từ đầu tháng này ----
        if (monthly)
        {
            var m0 = new DateTime(today.Year, today.Month, 1);
            for (var i = 0; i < 6; i++) { var a = m0.AddMonths(i); f.Periods.Add(new(a, a.AddMonths(1).AddDays(-1), a.ToString("MM/yyyy"))); }
        }
        else
        {
            var w0 = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
            for (var i = 0; i < 13; i++) { var a = w0.AddDays(7 * i); f.Periods.Add(new(a, a.AddDays(6), a.ToString("dd/MM"))); }
        }
        var end = f.Periods[^1].To;
        DateTime When(DateTime? d) => d.HasValue && d.Value.Date > today ? d.Value.Date : today;
        void Add(string cat, DateTime? date, decimal amount, string label, string? party, string? url)
        {
            var d = When(date);
            if (amount > 0 && d <= end) f.Items.Add(new CashItem(cat, d, Math.Round(amount, 0), label, party, url));
        }
        // Khoản thu dự kiến đã trễ hạn (chưa lập hoá đơn / chưa thu): chỉ tính theo tỷ lệ ước thu như nợ quá hạn
        void AddExpected(string cat, DateTime? date, decimal amount, string label, string? party, string? url)
        {
            if (date.HasValue && date.Value.Date < today)
                Add(cat, today, amount * Math.Clamp(s.OverdueCollectPct, 0, 100) / 100m, label + " · " + I18n.T("trễ {0} ngày", (today - date.Value.Date).Days), party, url);
            else Add(cat, date, amount, label, party, url);
        }

        // ---- Tiền vào ----
        var invoices = await _db.Invoices.IgnoreQueryFilters().AsNoTracking().Where(i => (i.Status == InvoiceStatus.Issued || i.Status == InvoiceStatus.PartiallyPaid) && i.Total > i.PaidAmount)
            .Select(i => new { i.Id, i.Symbol, i.Number, i.Total, i.PaidAmount, i.DueDate, i.InvoiceDate, Customer = i.Customer!.Name }).ToListAsync();
        foreach (var i in invoices)
        {
            var due = i.DueDate ?? i.InvoiceDate.AddDays(30);
            if (due.Date < today) Add("overdue", today, (i.Total - i.PaidAmount) * Math.Clamp(s.OverdueCollectPct, 0, 100) / 100m, I18n.T("HĐ {0} – {1} quá hạn {2} ngày", i.Symbol, i.Number, (today - due.Date).Days), i.Customer, $"/Invoices/Details/{i.Id}");
            else Add("invoices", due, i.Total - i.PaidAmount, I18n.T("HĐ {0} – {1}", i.Symbol, i.Number), i.Customer, $"/Invoices/Details/{i.Id}");
        }
        var schedule = await _db.PaymentScheduleItems.AsNoTracking()
            .Where(x => x.InvoiceId == null && !x.Skipped && x.Plan!.IsActive && x.DueDate <= end && x.Plan.Contract!.Status == ContractStatus.Active)
            .Select(x => new { x.ContractId, x.Seq, x.Amount, x.DueDate, x.Plan!.Contract!.Number, x.Plan.Contract.VatPercent, Customer = x.Plan.Contract.Customer!.Name }).ToListAsync();
        foreach (var x in schedule) AddExpected("schedule", x.DueDate, x.Amount * (1 + x.VatPercent / 100m), I18n.T("HĐ {0} – kỳ {1}", x.Number, x.Seq), x.Customer, $"/Contracts/Details/{x.ContractId}");
        var planned = await _db.ContractPaymentPlans.Where(p => p.IsActive).Select(p => p.ContractId).ToListAsync();
        var milestones = await _db.ContractMilestones.AsNoTracking()
            .Where(m => m.DueDate != null && m.DueDate <= end && !planned.Contains(m.ContractId) && m.Contract!.SignDate != null
                && (m.Contract.Status == ContractStatus.Active || m.Contract.Status == ContractStatus.Completed))
            .Select(m => new { m.Id, m.ContractId, m.Name, m.Amount, m.DueDate, m.Contract!.Number, Customer = m.Contract.Customer!.Name }).ToListAsync();
        var mids = milestones.Select(m => m.Id).ToList();
        var billed = await _db.Invoices.IgnoreQueryFilters().Where(i => i.MilestoneId != null && mids.Contains(i.MilestoneId.Value) && i.Status != InvoiceStatus.Cancelled)
            .GroupBy(i => i.MilestoneId!.Value).Select(g => new { g.Key, T = g.Sum(i => i.Total) }).ToDictionaryAsync(x => x.Key, x => x.T);
        foreach (var m in milestones) AddExpected("milestones", m.DueDate, m.Amount - billed.GetValueOrDefault(m.Id), I18n.T("HĐ {0} – {1}", m.Number, m.Name), m.Customer, $"/Contracts/Details/{m.ContractId}");
        if (s.IncludeOrders)
        {
            var orders = await _db.SalesOrders.IgnoreQueryFilters().AsNoTracking().Include(o => o.Lines).Include(o => o.Customer)
                .Where(o => o.ContractId == null && (o.Status == SalesOrderStatus.Confirmed || o.Status == SalesOrderStatus.PartiallyDelivered || o.Status == SalesOrderStatus.Delivered)).ToListAsync();
            foreach (var o in orders)
            {
                var open = o.Lines.Sum(l => Math.Max(0, l.Quantity - l.InvoicedQty) * l.UnitPrice) * (1 + o.VatPercent / 100m);
                AddExpected("orders", (o.RequestedDate ?? o.OrderDate).AddDays(30), open, I18n.T("Đơn {0}", o.Number), o.Customer?.Name, $"/Orders/Details/{o.Id}");
            }
        }
        if (s.IncludePipeline)
        {
            var opps = await _db.Opportunities.IgnoreQueryFilters().AsNoTracking().Where(o => o.Stage != OpportunityStage.ClosedWon && o.Stage != OpportunityStage.ClosedLost && o.ExpectedCloseDate != null && o.ExpectedCloseDate <= end)
                .Select(o => new { o.Id, o.Name, o.Amount, o.Probability, o.ExpectedCloseDate, Customer = o.Customer!.Name }).ToListAsync();
            foreach (var o in opps) Add("pipeline", o.ExpectedCloseDate!.Value.AddDays(30), o.Amount * o.Probability / 100m * 1.1m, I18n.T("{0} ({1}%)", o.Name, o.Probability), o.Customer, $"/Opportunities/Details/{o.Id}");
        }

        // ---- Tiền ra: nhà cung cấp ----
        var pos = await _db.PurchaseOrders.AsNoTracking().Include(p => p.Lines).Include(p => p.Supplier)
            .Where(p => p.Status == PurchaseStatus.Ordered || p.Status == PurchaseStatus.PartiallyReceived || p.Status == PurchaseStatus.Received || p.Status == PurchaseStatus.Closed).ToListAsync();
        var poIds = pos.Select(p => p.Id).ToList();
        var paidByPo = await _db.SupplierPayments.Where(p => p.PurchaseOrderId != null).GroupBy(p => p.PurchaseOrderId!.Value).Select(g => new { g.Key, A = g.Sum(p => p.Amount) }).ToDictionaryAsync(x => x.Key, x => x.A);
        var supplierCredit = await _db.SupplierPayments.Where(p => p.PurchaseOrderId == null).GroupBy(p => p.SupplierId).Select(g => new { g.Key, A = g.Sum(p => p.Amount) }).ToDictionaryAsync(x => x.Key, x => x.A);
        var returns = await _db.StockDocuments.Where(d => d.Kind == StockDocKind.SupplierReturn && !d.IsCancelled && d.SupplierId != null)
            .Select(d => new { SupplierId = d.SupplierId!.Value, d.PurchaseOrderId, V = d.ReturnValue ?? 0 }).ToListAsync();
        var returnedByPo = returns.Where(r => r.PurchaseOrderId != null).GroupBy(r => r.PurchaseOrderId!.Value).ToDictionary(g => g.Key, g => g.Sum(r => r.V));
        foreach (var r in returns.Where(r => r.PurchaseOrderId == null)) supplierCredit[r.SupplierId] = supplierCredit.GetValueOrDefault(r.SupplierId) + r.V;
        var lastReceipt = await _db.StockDocuments.Where(d => d.PurchaseOrderId != null && poIds.Contains(d.PurchaseOrderId.Value) && d.Kind == StockDocKind.Receipt && !d.IsCancelled)
            .GroupBy(d => d.PurchaseOrderId!.Value).Select(g => new { g.Key, D = g.Max(d => d.DocDate) }).ToDictionaryAsync(x => x.Key, x => x.D);
        foreach (var g in pos.GroupBy(p => p.SupplierId))
        {
            var credit = Math.Max(0, supplierCredit.GetValueOrDefault(g.Key));   // trả chung / trả hàng không theo đơn: trừ dần vào khoản đến hạn sớm nhất
            var term = g.First().Supplier?.PaymentTermDays ?? 30;
            var rows = new List<(string Cat, DateTime Due, decimal Amt, PurchaseOrder Po)>();
            foreach (var p in g)
            {
                var settled = paidByPo.GetValueOrDefault(p.Id) + returnedByPo.GetValueOrDefault(p.Id);
                var receivedOpen = p.ReceivedValue - settled;
                if (receivedOpen > 0) rows.Add(("payables", (lastReceipt.TryGetValue(p.Id, out var d) ? d : p.OrderDate).AddDays(term), receivedOpen, p));
                if (p.IsOpen)
                {
                    var remaining = Math.Round(p.Lines.Sum(l => Math.Max(0, l.Quantity - l.ReceivedQty) * l.UnitPrice) * (1 + p.VatPercent / 100m), 0) - Math.Max(0, -receivedOpen);
                    if (remaining > 0) rows.Add(("incoming", (p.ExpectedDate ?? today.AddDays(7)).AddDays(term), remaining, p));
                }
            }
            foreach (var r in rows.OrderBy(r => r.Due))
            {
                var take = Math.Min(credit, r.Amt); credit -= take;
                Add(r.Cat, r.Due, r.Amt - take, I18n.T("Đơn mua {0}", r.Po.Number), r.Po.Supplier?.Name, $"/Purchases/Details/{r.Po.Id}");
            }
        }

        // ---- Tiền ra: chi phí, hoàn tiền, cố định, nhập tay ----
        foreach (var e in await _db.Expenses.AsNoTracking().Where(e => e.Status == ExpenseStatus.Approved).Select(e => new { e.Id, e.Number, e.Amount, Owner = e.Owner!.FullName }).ToListAsync())
            Add("expenses", today, e.Amount, I18n.T("Chi phí {0}", e.Number), e.Owner, $"/Expenses/Details/{e.Id}");
        foreach (var r in await _db.Refunds.AsNoTracking().Where(r => r.Status == RefundStatus.Approved).Select(r => new { r.Id, r.Number, r.Amount, Customer = r.Customer!.Name }).ToListAsync())
            Add("refunds", today, r.Amount, I18n.T("Phiếu chi {0}", r.Number), r.Customer, $"/Complaints/RefundOf/{r.Id}");
        foreach (var d in DaysBetween(today.AddDays(1), end))
            foreach (var c in s.FixedCosts.Where(c => c.Amount > 0 && Math.Clamp(c.Day, 1, 28) == d.Day))
                Add("fixed", d, c.Amount, c.Name ?? I18n.T("Chi cố định"), null, null);
        foreach (var m in s.Manual.Where(m => m.Amount > 0 && m.Date.Date > today))
            Add(m.IsInflow ? "manual-in" : "manual-out", m.Date, m.Amount, m.Name ?? (m.IsInflow ? I18n.T("Khoản thu khác") : I18n.T("Khoản chi khác")), null, null);
        return f;
    }

    private static IEnumerable<DateTime> DaysBetween(DateTime from, DateTime to)
    {
        for (var d = from.Date; d <= to.Date; d = d.AddDays(1)) yield return d;
    }

    /// <summary>Tác vụ nền: số dư dự báo âm trong vài tuần tới thì báo quản trị / quản lý (mỗi ngày một lần)</summary>
    public async Task<int> AlertAsync(CancellationToken ct = default)
    {
        var s = await SettingsAsync();
        if (!s.AlertEnabled || s.AsOf == null) return 0;
        var f = await BuildAsync(false);
        var weeks = Math.Clamp(s.AlertWeeks, 1, 13);
        var neg = f.FirstNegative;
        if (neg < 0 || neg >= weeks) return 0;
        var p = f.Periods[neg];
        var users = await _db.Users.Where(u => u.IsActive && (u.Role == AppRoles.Admin || u.Role == AppRoles.Manager)).Select(u => u.Id).ToListAsync(ct);
        var key = $"cashflow:{DateTime.Today:yyyyMMdd}";
        var done = await _db.Notifications.Where(n => n.Key == key).Select(n => n.UserId).ToListAsync(ct);
        var n = 0;
        foreach (var u in users.Except(done))
        {
            _notify.Add(u, "alert", I18n.T("Dự báo thiếu tiền tuần {0}: số dư {1} đ", p.Label, f.Closing(neg).ToMoney()), "/CashFlow", key: key);
            n++;
        }
        if (n > 0) await _db.SaveChangesAsync(ct);
        return n;
    }
}

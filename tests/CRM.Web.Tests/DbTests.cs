using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace CRM.Web.Tests;

public class VoucherCheckTests
{
    private static async Task<TestDb> SetupAsync(Action<Promotion>? tweak = null)
    {
        var t = new TestDb();
        var p = new Promotion { Id = 1, Name = "P", Kind = DiscountKind.Amount, Value = 1_000_000, StartDate = DateTime.Today.AddDays(-1), PerCustomerLimit = 1, IsActive = true };
        tweak?.Invoke(p);
        t.Db.Promotions.Add(p);
        t.Db.Customers.Add(new Customer { Id = 200, Code = "KH0200", Name = "Khác", BranchId = 1 });
        t.Db.Vouchers.AddRange(new Voucher { Id = 1, PromotionId = 1, Code = "CHUNG" }, new Voucher { Id = 2, PromotionId = 1, Code = "RIENG", CustomerId = TestDb.CustomerId });
        await t.Db.SaveChangesAsync();
        return t;
    }

    [Fact]
    public async Task Personal_code_only_for_its_customer()
    {
        using var t = await SetupAsync();
        var svc = t.Get<VoucherService>();
        Assert.True((await svc.CheckAsync("rieng", TestDb.CustomerId, 5_000_000)).Ok);
        Assert.False((await svc.CheckAsync("RIENG", 200, 5_000_000)).Ok);
    }

    [Fact]
    public async Task Min_order_and_expiry_are_enforced()
    {
        using var t = await SetupAsync(p => p.MinOrder = 10_000_000);
        var svc = t.Get<VoucherService>();
        Assert.False((await svc.CheckAsync("CHUNG", TestDb.CustomerId, 9_999_999)).Ok);
        Assert.True((await svc.CheckAsync("CHUNG", TestDb.CustomerId, 10_000_000)).Ok);
        var v = await t.Db.Vouchers.FindAsync(1);
        v!.ExpiresAt = DateTime.Today.AddDays(-1);
        await t.Db.SaveChangesAsync();
        Assert.False((await svc.CheckAsync("CHUNG", TestDb.CustomerId, 10_000_000)).Ok);
    }

    [Fact]
    public async Task Per_customer_limit_ignores_the_document_being_edited()
    {
        using var t = await SetupAsync();
        t.Db.VoucherRedemptions.Add(new VoucherRedemption { VoucherId = 1, CustomerId = TestDb.CustomerId, QuoteId = 50, Amount = 1_000_000, Status = RedemptionStatus.Used });
        await t.Db.SaveChangesAsync();
        var svc = t.Get<VoucherService>();
        Assert.False((await svc.CheckAsync("CHUNG", TestDb.CustomerId, 5_000_000, quoteId: 51)).Ok);
        Assert.True((await svc.CheckAsync("CHUNG", TestDb.CustomerId, 5_000_000, quoteId: 50)).Ok);
    }
}

public class ApprovalFlowTests
{
    [Fact]
    public async Task Two_levels_run_in_order_and_requester_cannot_decide()
    {
        using var t = new TestDb();
        var svc = t.Get<ApprovalService>();
        var (r, err) = await svc.SubmitAsync(ApprovalKind.CreditOverride, nameof(Invoice), 9, "HĐ 9", 700_000_000, 600_000_000, 1, "lý do", TestDb.Sales1);
        Assert.Null(err);
        Assert.Equal(2, r!.Steps.Count);

        Assert.NotNull(await svc.DecideAsync(r.Id, true, null, TestDb.User(TestDb.Sales1, AppRoles.Sales), TestDb.Sales1));
        Assert.NotNull(await svc.DecideAsync(r.Id, true, null, TestDb.User(TestDb.Sales2, AppRoles.Sales), TestDb.Sales2));
        Assert.Null(await svc.DecideAsync(r.Id, true, "ok", TestDb.User(TestDb.Manager, AppRoles.Manager), TestDb.Manager));
        Assert.False(await svc.IsApprovedAsync(ApprovalKind.CreditOverride, nameof(Invoice), 9, 700_000_000));
        // Cấp 2 là quản trị: quản lý không duyệt được
        Assert.NotNull(await svc.DecideAsync(r.Id, true, null, TestDb.User(TestDb.Manager, AppRoles.Manager), TestDb.Manager));
        Assert.Null(await svc.DecideAsync(r.Id, true, null, TestDb.User(TestDb.Admin, AppRoles.Admin), TestDb.Admin));
        Assert.True(await svc.IsApprovedAsync(ApprovalKind.CreditOverride, nameof(Invoice), 9, 700_000_000));
        // Số tiền chứng từ đổi → không còn hiệu lực
        Assert.False(await svc.IsApprovedAsync(ApprovalKind.CreditOverride, nameof(Invoice), 9, 700_000_001));
    }

    [Fact]
    public async Task Reject_requires_a_reason_and_closes_remaining_levels()
    {
        using var t = new TestDb();
        var svc = t.Get<ApprovalService>();
        var (r, _) = await svc.SubmitAsync(ApprovalKind.CreditOverride, nameof(Invoice), 9, "HĐ 9", 700_000_000, 600_000_000, 1, null, TestDb.Sales1);
        var manager = TestDb.User(TestDb.Manager, AppRoles.Manager);
        Assert.NotNull(await svc.DecideAsync(r!.Id, false, " ", manager, TestDb.Manager));
        Assert.Null(await svc.DecideAsync(r.Id, false, "thiếu bảo lãnh", manager, TestDb.Manager));
        var saved = await t.Db.ApprovalRequests.Include(x => x.Steps).SingleAsync();
        Assert.Equal(ApprovalStatus.Rejected, saved.Status);
        Assert.Equal(ApprovalStepStatus.Skipped, saved.Steps.Single(s => s.Level == 2).Status);
    }

    [Fact]
    public async Task Delegate_can_approve_during_delegation_period()
    {
        using var t = new TestDb();
        t.Db.ApprovalDelegations.Add(new ApprovalDelegation { FromUserId = TestDb.Manager, ToUserId = TestDb.Sales2, FromDate = DateTime.Today, ToDate = DateTime.Today.AddDays(2) });
        await t.Db.SaveChangesAsync();
        var svc = t.Get<ApprovalService>();
        var (r, _) = await svc.SubmitAsync(ApprovalKind.CreditOverride, nameof(Invoice), 9, "HĐ 9", 10_000_000, 10_000_000, 1, null, TestDb.Sales1);
        Assert.Single((await svc.PendingForAsync(TestDb.User(TestDb.Sales2, AppRoles.Sales), TestDb.Sales2)));
        Assert.Null(await svc.DecideAsync(r!.Id, true, null, TestDb.User(TestDb.Sales2, AppRoles.Sales), TestDb.Sales2));
        Assert.True(await svc.IsApprovedAsync(ApprovalKind.CreditOverride, nameof(Invoice), 9, 10_000_000));
    }

    [Fact]
    public async Task Approving_refund_request_moves_refund_to_awaiting_payout()
    {
        using var t = new TestDb();
        t.Db.Refunds.Add(new Refund { Id = 7, Number = "PC-1", CustomerId = TestDb.CustomerId, Amount = 10_000_000 });
        await t.Db.SaveChangesAsync();
        var svc = t.Get<ApprovalService>();
        var (r, _) = await svc.SubmitAsync(ApprovalKind.Refund, nameof(Refund), 7, "Hoàn", 10_000_000, 10_000_000, 1, null, TestDb.Sales1);
        Assert.Null(await svc.DecideAsync(r!.Id, true, null, TestDb.User(TestDb.Manager, AppRoles.Manager), TestDb.Manager));
        Assert.Equal(RefundStatus.Approved, (await t.Db.Refunds.FindAsync(7))!.Status);
    }
}

public class BankMatchTests
{
    private static async Task<(TestDb, BankReconService)> SetupAsync()
    {
        var t = new TestDb();
        t.Db.Invoices.AddRange(
            new Invoice { Id = 1, Symbol = "1C26TCR", Number = "00000384", CustomerId = TestDb.CustomerId, Status = InvoiceStatus.Issued, Total = 346_610_000, InvoiceDate = DateTime.Today, BranchId = 1 },
            new Invoice { Id = 2, Symbol = "1C26TCR", Number = "00000385", CustomerId = TestDb.CustomerId, Status = InvoiceStatus.Issued, Total = 80_520_000, InvoiceDate = DateTime.Today, BranchId = 1 });
        await t.Db.SaveChangesAsync();
        // MatchAsync chỉ dùng CSDL
        return (t, new BankReconService(t.Db, null!, null!, null!, NullLogger<BankReconService>.Instance));
    }

    private static BankTransaction Tx(decimal amount, string description, string? payer = null) =>
        new() { TxDate = DateTime.Today, Amount = amount, Description = description, PayerName = payer, Fingerprint = Guid.NewGuid().ToString("N") };

    [Fact]
    public async Task Invoice_number_and_exact_amount_is_full_confidence()
    {
        var (t, svc) = await SetupAsync();
        using var _ = t;
        var tx = Tx(346_610_000, "CTY TT HD 00000384");
        await svc.MatchAsync(new[] { tx });
        Assert.Equal(BankTxStatus.Suggested, tx.Status);
        Assert.Equal(1, tx.InvoiceId);
        Assert.Equal(100, tx.MatchScore);
    }

    [Fact]
    public async Task Customer_code_and_exact_amount_is_high_confidence()
    {
        var (t, svc) = await SetupAsync();
        using var _ = t;
        var tx = Tx(80_520_000, "CK KH0100 thanh toan");
        await svc.MatchAsync(new[] { tx });
        Assert.Equal(2, tx.InvoiceId);
        Assert.True(tx.MatchScore >= BankReconService.HighConfidence);
    }

    [Fact]
    public async Task Amount_only_is_low_confidence_and_unrelated_line_stays_unmatched()
    {
        var (t, svc) = await SetupAsync();
        using var _ = t;
        var amountOnly = Tx(80_520_000, "chuyen tien");
        var interest = Tx(1_250, "LAI TIEN GUI");
        await svc.MatchAsync(new[] { amountOnly, interest });
        Assert.Equal(2, amountOnly.InvoiceId);
        Assert.True(amountOnly.MatchScore < BankReconService.HighConfidence);
        Assert.Equal(BankTxStatus.Unmatched, interest.Status);
    }
}

public class ComplaintRefundTests
{
    private static async Task<TestDb> SetupAsync()
    {
        var t = new TestDb();
        var inv = new Invoice { Id = 10, Symbol = "1C", Number = "1", CustomerId = TestDb.CustomerId, Status = InvoiceStatus.Paid, VatPercent = 10, BranchId = 1, InvoiceDate = DateTime.Today };
        inv.Lines.Add(new InvoiceLine { Id = 11, Description = "Máy", Quantity = 2, UnitPrice = 10_000_000 });
        inv.Recalculate();
        inv.PaidAmount = inv.Total;   // 22.000.000
        t.Db.Invoices.Add(inv);
        t.Db.Payments.Add(new Payment { Id = 20, Number = "PT-1", CustomerId = TestDb.CustomerId, InvoiceId = 10, Amount = inv.Total, Method = "CK", BranchId = 1 });
        t.Db.LoyaltyTransactions.Add(new LoyaltyTransaction { CustomerId = TestDb.CustomerId, Type = LoyaltyTxType.Earn, Points = 20, Remaining = 20, PaymentId = 20 });
        var c = await t.Db.Customers.FindAsync(TestDb.CustomerId);
        c!.LoyaltyPoints = 20; c.LoyaltyLifetime = 20;
        t.Db.Complaints.Add(new Complaint { Id = 30, Number = "KN-1", CustomerId = TestDb.CustomerId, InvoiceId = 10, Subject = "Lỗi" });
        await t.Db.SaveChangesAsync();
        return t;
    }

    [Fact]
    public async Task Returned_lines_suggest_refund_with_vat()
    {
        using var t = await SetupAsync();
        var c = await t.Db.Complaints.FindAsync(30);
        var suggest = await t.Get<ComplaintService>().SetLinesAsync(c!, new Dictionary<int, decimal> { [11] = 1 });
        Assert.Equal(11_000_000, suggest);
        Assert.Equal(10_000_000, (await t.Db.ComplaintLines.SingleAsync()).Amount);
    }

    [Fact]
    public async Task Returned_quantity_is_capped_at_bought_quantity()
    {
        using var t = await SetupAsync();
        var c = await t.Db.Complaints.FindAsync(30);
        Assert.Equal(22_000_000, await t.Get<ComplaintService>().SetLinesAsync(c!, new Dictionary<int, decimal> { [11] = 5 }));
    }

    [Fact]
    public async Task Refund_cannot_exceed_paid_amount()
    {
        using var t = await SetupAsync();
        var c = await t.Db.Complaints.FindAsync(30);
        var (r, err) = await t.Get<ComplaintService>().RequestRefundAsync(c!, 22_000_001, null, null, TestDb.Sales1);
        Assert.Null(r);
        Assert.NotNull(err);
    }

    [Fact]
    public async Task Refund_reverses_points_in_proportion_to_amount()
    {
        using var t = await SetupAsync();
        var pts = await t.Get<LoyaltyService>().ReverseForRefundAsync(TestDb.CustomerId, 10, 11_000_000, "PC-1", null);
        Assert.Equal(10, pts);                                   // hoàn một nửa số đã thu → thu hồi một nửa điểm đã tích
        var c = await t.Db.Customers.AsNoTracking().SingleAsync(x => x.Id == TestDb.CustomerId);
        Assert.Equal(10, c.LoyaltyPoints);
        Assert.Equal(10, c.LoyaltyLifetime);
    }

    [Fact]
    public async Task Points_reversal_never_goes_below_zero_balance()
    {
        using var t = await SetupAsync();
        var lot = await t.Db.LoyaltyTransactions.SingleAsync();
        lot.Remaining = 3;   // khách đã đổi phần lớn điểm
        var c = await t.Db.Customers.FindAsync(TestDb.CustomerId);
        c!.LoyaltyPoints = 3;
        await t.Db.SaveChangesAsync();
        Assert.Equal(3, await t.Get<LoyaltyService>().ReverseForRefundAsync(TestDb.CustomerId, 10, 22_000_000, "PC-1", null));
    }
}

public class CareTests
{
    [Fact]
    public async Task Due_counts_from_last_completed_activity_and_log_contact_closes_care_task()
    {
        using var t = new TestDb();
        var c = await t.Db.Customers.FindAsync(TestDb.CustomerId);
        c!.CreatedAt = DateTime.Today.AddDays(-200); c.CareIntervalDays = 30;
        t.Db.Activities.AddRange(
            new Activity { Subject = "Gọi", CustomerId = TestDb.CustomerId, OwnerId = TestDb.Sales1, Status = ActivityStatus.Completed, DueDate = DateTime.Today.AddDays(-50), CompletedAt = DateTime.Today.AddDays(-40), BranchId = 1 },
            new Activity { Subject = "Chăm sóc định kỳ: Công ty", CustomerId = TestDb.CustomerId, OwnerId = TestDb.Sales1, Status = ActivityStatus.Planned, DueDate = DateTime.Today, BranchId = 1 });
        await t.Db.SaveChangesAsync();
        var svc = t.Get<CareService>();
        var row = Assert.Single(await svc.ComputeAsync(t.Db.Customers));
        Assert.Equal(DateTime.Today.AddDays(-10), row.Due);
        Assert.Equal(10, row.DaysOverdue(DateTime.Today));

        await svc.LogContactAsync(TestDb.CustomerId, ActivityType.Meeting, "Hỏi thăm", TestDb.Sales1);
        row = Assert.Single(await svc.ComputeAsync(t.Db.Customers));
        Assert.Equal(DateTime.Today.AddDays(30), row.Due);
        Assert.Equal(ActivityType.Meeting, row.LastType);
        Assert.False(await t.Db.Activities.AnyAsync(a => a.Status == ActivityStatus.Planned));
    }

    [Fact]
    public async Task Prospects_and_inactive_are_not_tracked()
    {
        using var t = new TestDb();
        (await t.Db.Customers.FindAsync(TestDb.CustomerId))!.Type = CustomerType.Prospect;
        await t.Db.SaveChangesAsync();
        Assert.Empty(await t.Get<CareService>().ComputeAsync(t.Db.Customers));
    }
}

public class ExpenseTests
{
    private static async Task<(TestDb, Expense)> SetupAsync(decimal amount)
    {
        var t = new TestDb();
        var e = new Expense { Number = "CP-1", OwnerId = TestDb.Sales1, ExpenseDate = DateTime.Today, Category = ExpenseCategory.Entertainment, Amount = amount, Description = "Tiếp khách", CustomerId = TestDb.CustomerId };
        t.Db.Expenses.Add(e);
        await t.Db.SaveChangesAsync();
        return (t, e);
    }

    [Fact]
    public async Task Approve_reject_and_cancel_update_expense_status()
    {
        var (t, e) = await SetupAsync(5_000_000);
        using var _ = t;
        var svc = t.Get<ExpenseService>();
        var approvals = t.Get<ApprovalService>();
        var mgr = TestDb.User(TestDb.Manager, AppRoles.Manager);

        Assert.Null(await svc.SubmitAsync(e, TestDb.Sales1));
        Assert.Equal(ExpenseStatus.Submitted, e.Status);
        Assert.NotNull(await svc.SubmitAsync(e, TestDb.Sales1)); // không gửi lại khi đang chờ
        var req = await t.Db.ApprovalRequests.SingleAsync(r => r.Kind == ApprovalKind.Expense);
        Assert.Null(await approvals.DecideAsync(req.Id, false, "Thiếu hoá đơn", mgr, TestDb.Manager));
        Assert.Equal(ExpenseStatus.Rejected, e.Status);
        Assert.Equal("Thiếu hoá đơn", e.RejectReason);

        Assert.Null(await svc.SubmitAsync(e, TestDb.Sales1));
        req = await t.Db.ApprovalRequests.OrderBy(r => r.Id).LastAsync();
        Assert.Null(await approvals.CancelAsync(req.Id, TestDb.User(TestDb.Sales1, AppRoles.Sales), TestDb.Sales1));
        Assert.Equal(ExpenseStatus.Draft, e.Status);

        Assert.Null(await svc.SubmitAsync(e, TestDb.Sales1));
        Assert.NotNull(await svc.MarkPaidAsync(e, null, TestDb.Manager)); // chưa duyệt
        req = await t.Db.ApprovalRequests.OrderBy(r => r.Id).LastAsync();
        Assert.Null(await approvals.DecideAsync(req.Id, true, null, mgr, TestDb.Manager));
        Assert.Equal(ExpenseStatus.Approved, e.Status);
        Assert.Null(await svc.MarkPaidAsync(e, null, TestDb.Manager));
        Assert.Equal(ExpenseStatus.Paid, e.Status);
    }

    [Fact]
    public async Task Profit_subtracts_cost_and_approved_expenses_only()
    {
        var (t, e) = await SetupAsync(2_000_000);
        using var _ = t;
        t.Db.Products.Add(new Product { Id = 1, Code = "SP1", Name = "Máy", CostPrice = 6_000_000 });
        var inv = new Invoice { Id = 1, Symbol = "1C26TCR", Number = "1", CustomerId = TestDb.CustomerId, Status = InvoiceStatus.Issued, InvoiceDate = DateTime.Today, SubTotal = 20_000_000, VoucherDiscount = 1_000_000, Total = 20_520_000, BranchId = 1 };
        inv.Lines.Add(new InvoiceLine { ProductId = 1, Description = "Máy", Quantity = 2, UnitPrice = 10_000_000, LineTotal = 20_000_000 });
        t.Db.Invoices.Add(inv);
        t.Db.Expenses.Add(new Expense { Number = "CP-2", OwnerId = TestDb.Sales1, ExpenseDate = DateTime.Today, Amount = 3_000_000, Description = "Nháp", CustomerId = TestDb.CustomerId });
        e.Status = ExpenseStatus.Approved;
        await t.Db.SaveChangesAsync();
        var row = Assert.Single(await t.Get<ExpenseService>().ProfitAsync(t.Db.Customers, DateTime.Today.AddDays(-30), DateTime.Today));
        Assert.Equal(19_000_000, row.Revenue);
        Assert.Equal(12_000_000, row.Cost);
        Assert.Equal(2_000_000, row.Expense);
        Assert.Equal(5_000_000, row.Profit);
    }
}

public class InventoryOrderTests
{
    private const int W1 = 1, W2 = 2, Goods = 10, Service = 11;

    private static async Task<TestDb> SetupAsync()
    {
        var t = new TestDb();
        t.Db.Warehouses.AddRange(new Warehouse { Id = W1, Code = "K1", Name = "Kho 1" }, new Warehouse { Id = W2, Code = "K2", Name = "Kho 2" });
        t.Db.Products.AddRange(
            new Product { Id = Goods, Code = "MAY", Name = "Máy lọc", Type = ProductType.Goods, CostPrice = 1_000_000 },
            new Product { Id = Service, Code = "LD", Name = "Lắp đặt", Type = ProductType.Service });
        await t.Db.SaveChangesAsync();
        return t;
    }

    private static StockDocument Doc(StockDocKind kind, int wh, decimal qty, decimal? cost = null, decimal? counted = null, int? to = null) =>
        new() { Kind = kind, WarehouseId = wh, ToWarehouseId = to, DocDate = DateTime.Today, Lines = { new StockDocumentLine { ProductId = Goods, Quantity = qty, UnitCost = cost, CountedQty = counted } } };

    private static async Task<SalesOrder> OrderAsync(TestDb t, decimal goodsQty)
    {
        var o = new SalesOrder { Number = "DH-1", CustomerId = TestDb.CustomerId, OwnerId = TestDb.Sales1, WarehouseId = W1, VatPercent = 10 };
        o.Lines.Add(new SalesOrderLine { ProductId = Goods, Description = "Máy lọc", Quantity = goodsQty, UnitPrice = 2_000_000, SortOrder = 1 });
        o.Lines.Add(new SalesOrderLine { ProductId = Service, Description = "Lắp đặt", Quantity = 1, UnitPrice = 500_000, SortOrder = 2 });
        o.Recalculate();
        t.Db.SalesOrders.Add(o);
        await t.Db.SaveChangesAsync();
        return o;
    }

    [Fact]
    public async Task Receipt_updates_weighted_average_cost_and_issue_cannot_go_negative()
    {
        using var t = await SetupAsync();
        var inv = t.Get<InventoryService>();
        Assert.Null(await inv.PostAsync(Doc(StockDocKind.Receipt, W1, 10, cost: 1_000_000), TestDb.Admin));
        Assert.Null(await inv.PostAsync(Doc(StockDocKind.Receipt, W1, 10, cost: 2_000_000), TestDb.Admin));
        Assert.Equal(1_500_000, (await t.Db.Products.FindAsync(Goods))!.CostPrice);
        Assert.NotNull(await inv.PostAsync(Doc(StockDocKind.Issue, W1, 21), TestDb.Admin));
        Assert.Null(await inv.PostAsync(Doc(StockDocKind.Transfer, W1, 5, to: W2), TestDb.Admin));
        var on = await inv.OnHandAsync(new[] { Goods });
        Assert.Equal(15, on[(Goods, W1)]);
        Assert.Equal(5, on[(Goods, W2)]);
        // Kiểm kê: đếm 12 → ghi −3; đếm khớp thì không có gì để ghi
        var adj = Doc(StockDocKind.Adjustment, W1, 0, counted: 12);
        Assert.Null(await inv.PostAsync(adj, TestDb.Admin));
        Assert.Equal(-3, adj.Lines.Single().Quantity);
        Assert.NotNull(await inv.PostAsync(Doc(StockDocKind.Adjustment, W1, 0, counted: 12), TestDb.Admin));
        Assert.Equal(12, (await inv.OnHandAsync(new[] { Goods }, W1))[(Goods, W1)]);
    }

    [Fact]
    public async Task Cancel_document_reverses_and_refuses_when_stock_already_used()
    {
        using var t = await SetupAsync();
        var inv = t.Get<InventoryService>();
        var r1 = Doc(StockDocKind.Receipt, W1, 10);
        Assert.Null(await inv.PostAsync(r1, TestDb.Admin));
        Assert.Null(await inv.PostAsync(Doc(StockDocKind.Issue, W1, 4), TestDb.Admin));
        Assert.NotNull(await inv.CancelAsync(r1, TestDb.Admin)); // còn 6 < 10
        var r2 = Doc(StockDocKind.Receipt, W1, 3);
        Assert.Null(await inv.PostAsync(r2, TestDb.Admin));
        Assert.Null(await inv.CancelAsync(r2, TestDb.Admin));
        Assert.True(r2.IsCancelled);
        Assert.Equal(6, (await inv.OnHandAsync(new[] { Goods }))[(Goods, W1)]);
    }

    [Fact]
    public async Task Order_reserves_stock_delivers_in_parts_and_invoices_delivered_quantity()
    {
        using var t = await SetupAsync();
        var inv = t.Get<InventoryService>();
        var svc = t.Get<SalesOrderService>();
        Assert.Null(await inv.PostAsync(Doc(StockDocKind.Receipt, W1, 3), TestDb.Admin));
        var o = await OrderAsync(t, 5);
        var (err, warn) = await svc.ConfirmAsync(o);
        Assert.Null(err);
        Assert.NotNull(warn); // cần 5, chỉ có 3
        Assert.True(o.Lines.Single(l => l.ProductId == Goods).IsStockItem);
        Assert.False(o.Lines.Single(l => l.ProductId == Service).IsStockItem);
        Assert.Equal(-2, (await inv.AvailableAsync(new[] { Goods }))[Goods]);

        var goodsLine = o.Lines.Single(l => l.ProductId == Goods).Id;
        var (tooMuch, e1) = await svc.CreateDeliveryAsync(o, W1, DateTime.Today, new Dictionary<int, decimal> { [goodsLine] = 6 }, null, null, TestDb.Sales1);
        Assert.Null(tooMuch); Assert.NotNull(e1);
        var (d1, _) = await svc.CreateDeliveryAsync(o, W1, DateTime.Today, new Dictionary<int, decimal> { [goodsLine] = 4 }, null, null, TestDb.Sales1);
        Assert.NotNull(await svc.ShipAsync(d1!, TestDb.Sales1)); // kho chỉ có 3
        Assert.Null(await svc.CancelDeliveryAsync(d1!, TestDb.Sales1));
        var (d2, _) = await svc.CreateDeliveryAsync(o, W1, DateTime.Today, new Dictionary<int, decimal> { [goodsLine] = 3 }, null, null, TestDb.Sales1);
        Assert.Null(await svc.ShipAsync(d2!, TestDb.Sales1));
        await t.Db.Entry(o).ReloadAsync();
        var gl = await t.Db.SalesOrderLines.FindAsync(goodsLine);
        await t.Db.Entry(gl!).ReloadAsync();
        Assert.Equal(SalesOrderStatus.PartiallyDelivered, o.Status);
        Assert.Equal(3, gl!.DeliveredQty);
        Assert.Equal(0, (await inv.OnHandAsync(new[] { Goods }, W1))[(Goods, W1)]);

        // Hoá đơn gợi ý: 3 máy đã giao + dịch vụ; không vượt số lượng đặt
        var o2 = await t.Db.SalesOrders.Include(x => x.Lines).AsNoTracking().FirstAsync(x => x.Id == o.Id);
        var lines = SalesOrderService.InvoiceLines(o2);
        Assert.Equal(3, lines.Single(l => l.SalesOrderLineId == goodsLine).Quantity);
        Assert.Equal(1, lines.Single(l => l.SalesOrderLineId != goodsLine).Quantity);
        lines[0].Quantity = 6;
        Assert.NotNull(await svc.ValidateInvoiceAsync(o.Id, null, lines));
        lines[0].Quantity = 3;
        Assert.Null(await svc.ValidateInvoiceAsync(o.Id, null, lines));

        // Đã xuất kho thì không hủy đơn được; đóng đơn thì bỏ giữ hàng phần còn lại
        Assert.NotNull(await svc.CancelOrderAsync(o, null));
        Assert.Null(await svc.MarkDeliveredAsync(d2!, "Anh Nam", null, null, TestDb.Sales1));
        Assert.Equal(DeliveryStatus.Delivered, d2!.Status);
        Assert.NotNull(await svc.CancelDeliveryAsync(d2, TestDb.Sales1));
        Assert.Null(await svc.CloseAsync(o, "Khách không lấy thêm"));
        Assert.Equal(0, (await inv.AvailableAsync(new[] { Goods }))[Goods]);
    }
}

public class CompetitorTests
{
    [Fact]
    public async Task Win_loss_stats_by_competitor()
    {
        using var t = new TestDb();
        t.Db.Opportunities.AddRange(
            new Opportunity { Id = 1, Name = "A", CustomerId = TestDb.CustomerId, OwnerId = TestDb.Sales1, Amount = 100_000_000, Stage = OpportunityStage.ClosedWon, ClosedAt = DateTime.Today },
            new Opportunity { Id = 2, Name = "B", CustomerId = TestDb.CustomerId, OwnerId = TestDb.Sales1, Amount = 50_000_000, Stage = OpportunityStage.ClosedLost, ClosedAt = DateTime.Today, LostReason = "Giá cao" },
            new Opportunity { Id = 3, Name = "C", CustomerId = TestDb.CustomerId, OwnerId = TestDb.Sales2, Amount = 80_000_000, Stage = OpportunityStage.Proposal });
        await t.Db.SaveChangesAsync();
        var svc = t.Get<CompetitorService>();
        Assert.Null(await svc.AddToOpportunityAsync(1, null, "Đối thủ X", 90_000_000, null, TestDb.Sales1));
        var x = await t.Db.Competitors.SingleAsync();
        Assert.Null(await svc.AddToOpportunityAsync(2, x.Id, null, 40_000_000, null, TestDb.Sales1));
        Assert.Null(await svc.AddToOpportunityAsync(3, null, "Đối thủ X", null, null, TestDb.Sales2)); // trùng tên: dùng lại
        await svc.SetWinnerAsync(2, x.Id, TestDb.Sales1);
        Assert.Single(t.Db.Competitors);

        var all = (await svc.StatsAsync(t.Db.Opportunities, null, null)).Single();
        Assert.Equal((3, 1, 1, 1, 1), (all.Deals, all.Open, all.Won, all.Lost, all.LostToThem));
        Assert.Equal(50, all.WinRate);
        Assert.Equal(-15, all.PriceGap); // (−10% + −20%) / 2
        Assert.Equal(("Giá cao", 1), (await svc.LossReasonsAsync(t.Db.Opportunities, x.Id)).Single());
        // Nhân viên chỉ thấy cơ hội của mình
        var mine = (await svc.StatsAsync(t.Db.Opportunities.Where(o => o.OwnerId == TestDb.Sales2), null, null)).Single();
        Assert.Equal(1, mine.Deals);
    }
}

public class PurchasingTests
{
    private const int W1 = 1, W2 = 2, Goods = 10, Sup = 5;

    private static async Task<TestDb> SetupAsync()
    {
        var t = new TestDb();
        t.Db.Warehouses.AddRange(new Warehouse { Id = W1, Code = "K1", Name = "Kho 1" }, new Warehouse { Id = W2, Code = "LOI", Name = "Kho hàng lỗi" });
        t.Db.Products.Add(new Product { Id = Goods, Code = "MAY", Name = "Máy lọc", Type = ProductType.Goods, CostPrice = 1_000_000, MinStock = 10, IsActive = true });
        t.Db.Suppliers.Add(new Supplier { Id = Sup, Code = "NCC1", Name = "Nhà cung cấp 1", PaymentTermDays = 30 });
        await t.Db.SaveChangesAsync();
        return t;
    }

    private static async Task<PurchaseOrder> PoAsync(TestDb t, decimal qty, decimal price)
    {
        var po = new PurchaseOrder { Number = "MH-1", SupplierId = Sup, WarehouseId = W1, OwnerId = TestDb.Sales1, VatPercent = 10 };
        po.Lines.Add(new PurchaseOrderLine { ProductId = Goods, Description = "Máy lọc", Quantity = qty, UnitPrice = price, SortOrder = 1 });
        po.Recalculate();
        t.Db.PurchaseOrders.Add(po);
        await t.Db.SaveChangesAsync();
        return po;
    }

    [Fact]
    public async Task Small_order_is_placed_directly_large_order_goes_through_approval()
    {
        using var t = await SetupAsync();
        var svc = t.Get<PurchaseService>();
        var small = await PoAsync(t, 5, 2_000_000);   // 11 triệu < 20 triệu
        Assert.Null(await svc.SubmitAsync(small, TestDb.Sales1));
        Assert.Equal(PurchaseStatus.Ordered, small.Status);

        var big = await PoAsync(t, 20, 2_000_000);    // 44 triệu → quản lý duyệt
        big.Number = "MH-2"; await t.Db.SaveChangesAsync();
        Assert.Null(await svc.SubmitAsync(big, TestDb.Sales1));
        Assert.Equal(PurchaseStatus.Pending, big.Status);
        var approvals = t.Get<ApprovalService>();
        var req = await t.Db.ApprovalRequests.SingleAsync(r => r.Kind == ApprovalKind.Purchase);
        Assert.Null(await approvals.DecideAsync(req.Id, false, "Giá cao", TestDb.User(TestDb.Manager, AppRoles.Manager), TestDb.Manager));
        Assert.Equal(PurchaseStatus.Draft, big.Status);
        Assert.Equal("Giá cao", big.RejectReason);
        Assert.Null(await svc.SubmitAsync(big, TestDb.Sales1));
        req = await t.Db.ApprovalRequests.OrderBy(r => r.Id).LastAsync();
        Assert.Null(await approvals.DecideAsync(req.Id, true, null, TestDb.User(TestDb.Manager, AppRoles.Manager), TestDb.Manager));
        Assert.Equal(PurchaseStatus.Ordered, big.Status);
    }

    [Fact]
    public async Task Receiving_posts_stock_updates_cost_and_payables()
    {
        using var t = await SetupAsync();
        var svc = t.Get<PurchaseService>();
        var stock = t.Get<InventoryService>();
        var po = await PoAsync(t, 10, 3_000_000);
        Assert.Null(await svc.SubmitAsync(po, TestDb.Manager)); // 33 triệu: quản lý gửi → cần người khác duyệt
        var req = await t.Db.ApprovalRequests.SingleAsync();
        Assert.Null(await t.Get<ApprovalService>().DecideAsync(req.Id, true, null, TestDb.User(TestDb.Admin, AppRoles.Admin), TestDb.Admin));
        Assert.True(po.IsOpen);

        // Gợi ý đặt hàng: tồn tối thiểu 10, khả dụng 0, đang về 10 → không gợi ý
        Assert.Empty(await svc.ReorderAsync());

        var line = po.Lines.Single().Id;
        var (bad, e1) = await svc.ReceiveAsync(po, W1, DateTime.Today, new Dictionary<int, decimal> { [line] = 11 }, null, null, TestDb.Sales1);
        Assert.Null(bad); Assert.NotNull(e1);
        var (doc, _) = await svc.ReceiveAsync(po, W1, DateTime.Today.AddDays(-40), new Dictionary<int, decimal> { [line] = 4 }, "HD-77", null, TestDb.Sales1);
        Assert.NotNull(doc);
        Assert.Equal(PurchaseStatus.PartiallyReceived, po.Status);
        Assert.Equal("HD-77", po.SupplierInvoiceNo);
        Assert.Equal(4, (await stock.OnHandAsync(new[] { Goods }))[(Goods, W1)]);
        Assert.Equal(3_000_000, (await t.Db.Products.FindAsync(Goods))!.CostPrice);
        Assert.Equal(6, (await svc.OnOrderAsync())[Goods]);

        // Công nợ: 4 × 3 triệu × 1,1 = 13,2 triệu; nhận từ 40 ngày trước, hạn 30 ngày → quá hạn
        var pay = Assert.Single(await svc.PayablesAsync());
        Assert.Equal(13_200_000, pay.Balance);
        Assert.Equal(13_200_000, pay.Overdue);
        Assert.NotNull((await svc.PayAsync(Sup, po.Id, 40_000_000, DateTime.Today, null, null, null, TestDb.Manager)).Error); // vượt tổng đơn 33 triệu
        Assert.Null((await svc.PayAsync(Sup, po.Id, 10_000_000, DateTime.Today, "CK", "UNC1", null, TestDb.Manager)).Error);
        Assert.Equal(3_200_000, (await svc.PayablesAsync()).Single().Balance);

        // Hủy phiếu nhập → số đã nhận trả về 0; đơn đã có phiếu chi thì không hủy đơn được
        Assert.Null(await stock.CancelAsync(doc!, TestDb.Manager));
        await svc.RefreshAsync(po.Id);
        Assert.Equal(0, po.Lines.Single().ReceivedQty);
        Assert.Equal(PurchaseStatus.Ordered, po.Status);
        Assert.NotNull(await svc.CancelAsync(po, null));
        Assert.Null(await svc.CloseAsync(po, "Không nhận nữa"));
        Assert.Equal(10, Assert.Single(await svc.ReorderAsync()).Suggested);
    }

    [Fact]
    public async Task Complaint_returns_go_back_into_stock_and_replacement_is_issued()
    {
        using var t = await SetupAsync();
        var inv = new Invoice { Id = 40, Symbol = "1C", Number = "9", CustomerId = TestDb.CustomerId, Status = InvoiceStatus.Paid, VatPercent = 10, BranchId = 1, InvoiceDate = DateTime.Today };
        inv.Lines.Add(new InvoiceLine { Id = 41, ProductId = Goods, Description = "Máy lọc", Quantity = 3, UnitPrice = 5_000_000 });
        inv.Recalculate();
        t.Db.Invoices.Add(inv);
        t.Db.Complaints.Add(new Complaint { Id = 50, Number = "KN-9", CustomerId = TestDb.CustomerId, InvoiceId = 40, Subject = "Máy lỗi" });
        await t.Db.SaveChangesAsync();
        var svc = t.Get<ComplaintService>();
        var c = (await t.Db.Complaints.FindAsync(50))!;
        await svc.SetLinesAsync(c, new Dictionary<int, decimal> { [41] = 2 });
        var cl = await t.Db.ComplaintLines.SingleAsync();

        Assert.NotNull((await svc.ReceiveReturnAsync(c, W2, new Dictionary<int, decimal> { [cl.Id] = 3 }, null, TestDb.Sales1)).Error);
        var (doc, err) = await svc.ReceiveReturnAsync(c, W2, new Dictionary<int, decimal> { [cl.Id] = 2 }, "Hỏng nguồn", TestDb.Sales1);
        Assert.Null(err);
        Assert.Equal(StockDocKind.Return, doc!.Kind);
        Assert.StartsWith("TH-", doc.Number);
        Assert.Equal(2, (await svc.ReturnedAsync(50))[cl.Id]);
        Assert.NotNull((await svc.ReceiveReturnAsync(c, W2, new Dictionary<int, decimal> { [cl.Id] = 1 }, null, TestDb.Sales1)).Error);
        var on = await t.Get<InventoryService>().OnHandAsync(new[] { Goods });
        Assert.Equal(2, on[(Goods, W2)]);

        // Xuất hàng đổi từ kho chưa có hàng → lỗi; từ kho có hàng → được
        Assert.NotNull((await svc.IssueReplacementAsync(c, W1, Goods, 1, null, TestDb.Sales1)).Error);
        var (rep, rerr) = await svc.IssueReplacementAsync(c, W2, Goods, 1, null, TestDb.Sales1);
        Assert.Null(rerr);
        Assert.Equal(50, rep!.ComplaintId);
        Assert.Equal(1, (await t.Get<InventoryService>().OnHandAsync(new[] { Goods }))[(Goods, W2)]);
    }
}

public class SupplierReturnAndMarginTests
{
    private const int W = 1, Goods = 10, Sup = 5;

    private static async Task<(TestDb, PurchaseOrder)> SetupAsync()
    {
        var t = new TestDb();
        t.Db.Warehouses.Add(new Warehouse { Id = W, Code = "K1", Name = "Kho 1" });
        t.Db.Products.Add(new Product { Id = Goods, Code = "MAY", Name = "Máy lọc", Type = ProductType.Goods, CostPrice = 0, Category = "Máy", IsActive = true });
        t.Db.Suppliers.Add(new Supplier { Id = Sup, Code = "NCC1", Name = "Nhà cung cấp 1", PaymentTermDays = 30 });
        var po = new PurchaseOrder { Number = "MH-1", SupplierId = Sup, WarehouseId = W, VatPercent = 10, Status = PurchaseStatus.Ordered };
        po.Lines.Add(new PurchaseOrderLine { ProductId = Goods, Description = "Máy lọc", Quantity = 10, UnitPrice = 1_000_000, SortOrder = 1 });
        po.Recalculate();
        t.Db.PurchaseOrders.Add(po);
        await t.Db.SaveChangesAsync();
        var line = po.Lines.Single().Id;
        Assert.Null((await t.Get<PurchaseService>().ReceiveAsync(po, W, DateTime.Today, new Dictionary<int, decimal> { [line] = 10 }, null, null, TestDb.Manager)).Error);
        return (t, po);
    }

    [Fact]
    public async Task Return_to_supplier_reduces_stock_and_payables()
    {
        var (t, po) = await SetupAsync();
        using var _ = t;
        var svc = t.Get<PurchaseService>();
        Assert.Equal(11_000_000, (await svc.PayablesAsync()).Single().Balance);
        Assert.NotNull((await svc.SupplierReturnAsync(Sup, po.Id, W, DateTime.Today, 0, new[] { new SupplierReturnLine(Goods, 11, null) }, null, TestDb.Manager)).Error);
        var (doc, err) = await svc.SupplierReturnAsync(Sup, po.Id, W, DateTime.Today, 0, new[] { new SupplierReturnLine(Goods, 3, null) }, "Lỗi", TestDb.Manager);
        Assert.Null(err);
        Assert.StartsWith("TN-", doc!.Number);
        Assert.Equal(3_300_000, doc.ReturnValue); // 3 × 1 triệu × VAT 10% của đơn
        Assert.Equal(7, (await t.Get<InventoryService>().OnHandAsync(new[] { Goods }))[(Goods, W)]);
        var pay = (await svc.PayablesAsync()).Single();
        Assert.Equal((11_000_000m, 3_300_000m, 7_700_000m), (pay.Received, pay.Returned, pay.Balance));
        Assert.NotNull((await svc.SupplierReturnAsync(Sup, po.Id, W, DateTime.Today, 0, new[] { new SupplierReturnLine(Goods, 8, null) }, null, TestDb.Manager)).Error); // còn 7 chưa trả

        // Trả tiền rồi nhà cung cấp hoàn lại một phần (phiếu chi âm)
        Assert.Null((await svc.PayAsync(Sup, po.Id, 11_000_000, DateTime.Today, null, null, null, TestDb.Manager)).Error);
        Assert.Equal(-3_300_000, (await svc.PayablesAsync()).Single().Balance);
        Assert.Null((await svc.SupplierRefundAsync(Sup, 3_300_000, DateTime.Today, "CK", null, null, TestDb.Manager)).Error);
        Assert.Equal(0, (await svc.PayablesAsync()).Single().Balance);

        // Hủy phiếu trả → hàng về lại kho, công nợ tăng lại
        Assert.Null(await t.Get<InventoryService>().CancelAsync(doc, TestDb.Manager));
        Assert.Equal(3_300_000, (await svc.PayablesAsync()).Single().Balance);
    }

    [Fact]
    public async Task Gross_margin_uses_cost_fixed_on_invoice_and_stock_movement_balances()
    {
        var (t, _) = await SetupAsync();
        using var __ = t;
        Assert.Equal(1_000_000, (await t.Db.Products.FindAsync(Goods))!.CostPrice);
        var inv = new Invoice { Id = 70, Symbol = "1C", Number = "70", CustomerId = TestDb.CustomerId, OwnerId = TestDb.Sales1, Status = InvoiceStatus.Issued, VatPercent = 10, BranchId = 1, InvoiceDate = DateTime.Today, VoucherDiscount = 500_000 };
        inv.Lines.Add(new InvoiceLine { ProductId = Goods, Description = "Máy lọc", Quantity = 2, UnitPrice = 2_500_000, UnitCost = 1_200_000 });
        inv.Lines.Add(new InvoiceLine { Description = "Lắp đặt", Quantity = 1, UnitPrice = 500_000 });
        inv.Recalculate();
        t.Db.Invoices.Add(inv);
        await t.Db.SaveChangesAsync();
        var ctx = new CRM.Web.Infrastructure.Reports.ReportContext { Db = t.Db, User = TestDb.User(TestDb.Admin, AppRoles.Admin), Filter = new() { From = DateTime.Today.AddDays(-1), To = DateTime.Today } };

        var byProduct = await CRM.Web.Infrastructure.Reports.StandardReports.Find("gross-margin-product")!.Run(ctx);
        // Voucher 500 nghìn trên tiền hàng 5,5 triệu phân bổ theo tỷ lệ: máy 5 triệu → 4.545.455; giá vốn 2 × 1,2 triệu (giá chốt, không phải 1 triệu hiện tại)
        var may = byProduct.Rows.Single(r => (string?)r[0] == "MAY");
        Assert.Equal(4_545_455m, may[4]);
        Assert.Equal(2_400_000m, may[5]);
        Assert.Equal(2_145_455m, may[6]);
        var service = byProduct.Rows.Single(r => (string?)r[1] == "Lắp đặt");
        Assert.Equal(0m, service[5]);

        var byCategory = await CRM.Web.Infrastructure.Reports.StandardReports.Find("gross-margin-category")!.Run(ctx);
        Assert.Equal(2, byCategory.Rows.Count);

        var movement = await CRM.Web.Infrastructure.Reports.StandardReports.Find("stock-movement")!.Run(ctx);
        var row = movement.Rows.Single();
        Assert.Equal(10m, row[4]);   // nhập mua
        Assert.Equal(10m, row[10]);  // tồn cuối kỳ
    }
}

public class CashFlowTests
{
    [Fact]
    public async Task Forecast_rolls_balance_forward_and_buckets_receivables_and_payables()
    {
        using var t = new TestDb();
        var today = DateTime.Today;
        await t.Get<SettingsStore>().SaveAsync(CashFlowSettings.Key, new CashFlowSettings
        {
            CashBalance = 100_000_000, AsOf = today.AddDays(-2), OverdueCollectPct = 50,
            FixedCosts = { new CashFixedCost { Name = "Lương", Amount = 30_000_000, Day = today.Day <= 14 ? 20 : 5 } },
            Manual = { new CashManualItem { Name = "Vay ngân hàng", Amount = 50_000_000, Date = today.AddDays(14), IsInflow = true } }
        });
        // Thu thực tế hôm qua (+10 triệu), trả nhà cung cấp hôm qua (−1 triệu, theo đơn bên dưới)
        t.Db.Payments.Add(new Payment { Number = "PT-1", CustomerId = TestDb.CustomerId, Amount = 10_000_000, Method = "CK", BranchId = 1, PaymentDate = today.AddDays(-1) });
        t.Db.Invoices.AddRange(
            new Invoice { Id = 80, Symbol = "1C", Number = "80", CustomerId = TestDb.CustomerId, Status = InvoiceStatus.Issued, Total = 20_000_000, InvoiceDate = today.AddDays(-40), DueDate = today.AddDays(-10), BranchId = 1 },
            new Invoice { Id = 81, Symbol = "1C", Number = "81", CustomerId = TestDb.CustomerId, Status = InvoiceStatus.PartiallyPaid, Total = 40_000_000, PaidAmount = 10_000_000, InvoiceDate = today, DueDate = today.AddDays(20), BranchId = 1 });
        t.Db.Warehouses.Add(new Warehouse { Id = 1, Code = "K", Name = "Kho" });
        t.Db.Products.Add(new Product { Id = 10, Code = "MAY", Name = "Máy", Type = ProductType.Goods });
        t.Db.Suppliers.Add(new Supplier { Id = 5, Code = "NCC", Name = "NCC", PaymentTermDays = 30 });
        var po = new PurchaseOrder { Id = 90, Number = "MH-1", SupplierId = 5, WarehouseId = 1, VatPercent = 10, Status = PurchaseStatus.PartiallyReceived, ExpectedDate = today.AddDays(5) };
        po.Lines.Add(new PurchaseOrderLine { ProductId = 10, Description = "Máy", Quantity = 10, UnitPrice = 1_000_000, ReceivedQty = 4, SortOrder = 1 });
        po.Recalculate();
        t.Db.PurchaseOrders.Add(po);
        t.Db.StockDocuments.Add(new StockDocument { Number = "NK-1", Kind = StockDocKind.Receipt, WarehouseId = 1, PurchaseOrderId = 90, DocDate = today.AddDays(-40) });
        t.Db.SupplierPayments.Add(new SupplierPayment { Number = "C1", SupplierId = 5, PurchaseOrderId = 90, Amount = 1_000_000, PaymentDate = today.AddDays(-1) });
        t.Db.Expenses.Add(new Expense { Number = "CP-1", OwnerId = TestDb.Sales1, Amount = 2_000_000, Description = "Tiếp khách", Status = ExpenseStatus.Approved, ExpenseDate = today });
        await t.Db.SaveChangesAsync();

        var f = await t.Get<CashFlowService>().BuildAsync(false);
        Assert.Equal(13, f.Periods.Count);
        Assert.Equal(109_000_000, f.Opening); // 100 + 10 − 1 (ngày chi cố định không rơi vào 2 ngày qua)
        Assert.Equal(10_000_000, f.Sum("overdue", 0));                  // 50% của 20 triệu quá hạn
        Assert.Equal(30_000_000, f.Items.Where(x => x.Category == "invoices").Sum(x => x.Amount));
        Assert.Equal(3_400_000, f.Sum("payables", 0));                  // 4 × 1 triệu × 1,1 − 1 triệu đã trả, quá hạn → kỳ đầu
        var incoming = Assert.Single(f.Items, x => x.Category == "incoming");
        Assert.Equal(6_600_000, incoming.Amount);
        Assert.Equal(today.AddDays(35), incoming.Date);
        Assert.Equal(2_000_000, f.Sum("expenses", 0));
        Assert.Equal(50_000_000, f.Items.Single(x => x.Category == "manual-in").Amount);
        Assert.InRange(f.Items.Count(x => x.Category == "fixed"), 3, 4);
        var all = f.Items.Where(x => CashFlowService.Inflows.Any(c => c.Key == x.Category)).Sum(x => x.Amount) - f.Items.Where(x => CashFlowService.Outflows.Any(c => c.Key == x.Category)).Sum(x => x.Amount);
        Assert.Equal(f.Opening + all, f.Closing(12));
    }

    [Fact]
    public async Task Shortfall_alert_is_sent_once_per_day_to_admins_and_managers()
    {
        using var t = new TestDb();
        await t.Get<SettingsStore>().SaveAsync(CashFlowSettings.Key, new CashFlowSettings { CashBalance = -1_000_000, AsOf = DateTime.Today, AlertWeeks = 2 });
        var svc = t.Get<CashFlowService>();
        Assert.Equal(2, await svc.AlertAsync());
        Assert.Equal(0, await svc.AlertAsync());
        Assert.Equal(new[] { TestDb.Admin, TestDb.Manager }, await t.Db.Notifications.Where(n => n.Key!.StartsWith("cashflow:")).Select(n => n.UserId).OrderBy(x => x).ToArrayAsync());
    }
}

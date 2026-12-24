using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;

namespace CRM.Web.Tests;

public class BankStatementParserTests
{
    [Theory]
    [InlineData("1.500.000", 1_500_000)]
    [InlineData("1,500,000", 1_500_000)]
    [InlineData("1500000.00", 1_500_000)]
    [InlineData("1.500.000,50", 1_500_000.50)]
    [InlineData("+2,000,000 VND", 2_000_000)]
    [InlineData("1.250", 1_250)]
    [InlineData("12,5", 12.5)]
    [InlineData("-5.000.000", -5_000_000)]
    [InlineData("(300.000)", -300_000)]
    public void ParseMoney_reads_vietnamese_and_international_formats(string input, double expected) =>
        Assert.Equal((decimal)expected, BankStatementParser.ParseMoney(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    public void ParseMoney_returns_null_for_non_numbers(string? input) => Assert.Null(BankStatementParser.ParseMoney(input));

    [Theory]
    [InlineData("24/12/2026", 2026, 12, 24)]
    [InlineData("2026-12-24", 2026, 12, 24)]
    [InlineData("4/1/2027", 2027, 1, 4)]
    [InlineData("24/12/2026 10:15:00", 2026, 12, 24)]
    [InlineData("Ngày 24/12/2026 10:15 SA", 2026, 12, 24)]
    public void ParseDate_reads_common_formats(string input, int y, int m, int d) =>
        Assert.Equal(new DateTime(y, m, d), BankStatementParser.ParseDate(input));

    [Fact]
    public void Detect_finds_header_below_bank_title_rows_and_parse_keeps_only_credits()
    {
        var rows = new List<string[]>
        {
            new[] { "NGÂN HÀNG TMCP", "", "", "", "" },
            new[] { "SAO KÊ TÀI KHOẢN 0071001234567", "", "", "", "" },
            new[] { "Ngày giao dịch", "Số tham chiếu", "Diễn giải", "Tên đối ứng", "Số tiền" },
            new[] { "20/12/2026", "FT1", "TT HD 00000384", "CTY A", "346.610.000" },
            new[] { "21/12/2026", "FT2", "PHI QUAN LY", "", "-5.000.000" },
            new[] { "Tổng cộng", "", "", "", "341.610.000" },
        };
        var map = BankStatementParser.Detect(rows);
        Assert.Equal(2, map.HeaderRow);
        Assert.Equal(0, map.Date);
        Assert.Equal(4, map.Credit);
        Assert.Equal(2, map.Description);
        Assert.Equal(1, map.Reference);
        Assert.Equal(3, map.PayerName);
        var lines = BankStatementParser.Parse(rows, map);
        var l = Assert.Single(lines);
        Assert.Equal(346_610_000m, l.Amount);
        Assert.Equal("FT1", l.Reference);
    }

    [Fact]
    public void Fold_removes_diacritics_and_punctuation() =>
        Assert.Equal("THANH TOAN HOA DON 00000384 DUONG", BankReconService.Fold("Thanh toán hoá đơn #00000384 – Đường"));

    [Fact]
    public void Fingerprint_ignores_case_and_accents_but_not_amount()
    {
        var a = new BankLine(new DateTime(2026, 12, 20), 1_000_000, "Thanh toán HĐ", "FT1", null, null);
        var b = a with { Description = "THANH TOAN HD" };
        Assert.Equal(BankReconService.Fingerprint(a), BankReconService.Fingerprint(b));
        Assert.NotEqual(BankReconService.Fingerprint(a), BankReconService.Fingerprint(a with { Amount = 1_000_001 }));
    }
}

public class DocumentTotalsTests
{
    [Fact]
    public void Quote_voucher_is_applied_after_percent_discount_and_before_vat()
    {
        var q = new Quote { DiscountPercent = 10, VatPercent = 10, VoucherDiscount = 5_000_000 };
        q.Lines.Add(new QuoteLine { Quantity = 2, UnitPrice = 50_000_000 });
        q.Recalculate();
        Assert.Equal(100_000_000, q.SubTotal);
        Assert.Equal(10_000_000, q.DiscountAmount);
        Assert.Equal(8_500_000, q.VatAmount);            // (100 − 10 − 5) × 10%
        Assert.Equal(93_500_000, q.Total);
    }

    [Fact]
    public void Quote_voucher_cannot_exceed_amount_after_discount()
    {
        var q = new Quote { DiscountPercent = 50, VatPercent = 10, VoucherDiscount = 999_000_000 };
        q.Lines.Add(new QuoteLine { Quantity = 1, UnitPrice = 10_000_000 });
        q.Recalculate();
        Assert.Equal(5_000_000, q.VoucherDiscount);
        Assert.Equal(0, q.Total);
    }

    [Fact]
    public void Quote_line_discount_is_applied_per_line()
    {
        var l = new QuoteLine { Quantity = 3, UnitPrice = 1_000_000, DiscountPercent = 5 };
        l.Recalculate();
        Assert.Equal(2_850_000, l.LineTotal);
    }

    [Fact]
    public void Invoice_vat_is_computed_on_subtotal_minus_voucher()
    {
        var i = new Invoice { VatPercent = 8, VoucherDiscount = 1_000_000 };
        i.Lines.Add(new InvoiceLine { Quantity = 1, UnitPrice = 11_000_000 });
        i.Recalculate();
        Assert.Equal(800_000, i.VatAmount);
        Assert.Equal(10_800_000, i.Total);
    }

    [Fact]
    public void Invoice_payment_status_follows_paid_amount()
    {
        var i = new Invoice { Status = InvoiceStatus.Issued, VatPercent = 0 };
        i.Lines.Add(new InvoiceLine { Quantity = 1, UnitPrice = 1_000_000 });
        i.Recalculate();
        i.ApplyPayments(400_000);
        Assert.Equal(InvoiceStatus.PartiallyPaid, i.Status);
        Assert.Equal(600_000, i.Outstanding);
        i.ApplyPayments(1_000_000);
        Assert.Equal(InvoiceStatus.Paid, i.Status);
    }
}

public class VoucherAmountTests
{
    [Fact]
    public void Percent_is_capped_by_max_discount() =>
        Assert.Equal(50_000_000, VoucherService.AmountFor(new Promotion { Kind = DiscountKind.Percent, Value = 10, MaxDiscount = 50_000_000 }, 675_000_000));

    [Fact]
    public void Amount_never_exceeds_base() =>
        Assert.Equal(3_000_000, VoucherService.AmountFor(new Promotion { Kind = DiscountKind.Amount, Value = 20_000_000 }, 3_000_000));

    [Fact]
    public void Zero_base_gives_zero() =>
        Assert.Equal(0, VoucherService.AmountFor(new Promotion { Kind = DiscountKind.Percent, Value = 10 }, 0));

    [Fact]
    public void Normalize_trims_and_uppercases() => Assert.Equal("TET10", VoucherService.Normalize("  tet10 "));
}

public class ApprovalPolicyTests
{
    [Fact]
    public void Levels_with_threshold_at_or_below_amount_apply_in_order()
    {
        var p = new ApprovalPolicy();
        Assert.Single(p.LevelsFor(ApprovalKind.CreditOverride, 54_000_000));
        var two = p.LevelsFor(ApprovalKind.CreditOverride, 600_000_000);
        Assert.Equal(new[] { AppRoles.Manager, AppRoles.Admin }, two.Select(l => l.Role));
    }

    [Fact]
    public void Disabled_kind_needs_no_approval() => Assert.Empty(new ApprovalPolicy().LevelsFor(ApprovalKind.Contract, 10_000_000_000));

    [Fact]
    public void Refund_defaults_manager_then_director_from_50m()
    {
        var p = new ApprovalPolicy();
        Assert.Single(p.LevelsFor(ApprovalKind.Refund, 10_000_000));
        Assert.Equal(2, p.LevelsFor(ApprovalKind.Refund, 50_000_000).Count);
    }
}

public class CreditCheckTests
{
    [Fact]
    public void Over_limit_reports_overrun()
    {
        var c = new CreditCheck(100_000_000, 80_520_000, 73_810_000, null, 0, 0);
        Assert.True(c.OverLimit);
        Assert.True(c.Exceeded);
        Assert.Equal(54_330_000, c.Overrun);
    }

    [Fact]
    public void Overdue_days_beyond_limit_exceed_without_overrun()
    {
        var c = new CreditCheck(null, 10, 10, 30, 45, 10);
        Assert.False(c.OverLimit);
        Assert.True(c.OverDays);
        Assert.Equal(0, c.Overrun);
    }

    [Fact]
    public void Within_limit_is_ok() => Assert.False(new CreditCheck(100, 50, 50, 30, 30, 0).Exceeded);
}

public class ContractYearTests
{
    private static Contract C(DateTime start, DateTime? end = null) => new() { Status = ContractStatus.Active, StartDate = start, EndDate = end };

    [Theory]
    [InlineData("2026-12-24", "2026-06-14", "2027-06-13")]
    [InlineData("2027-06-14", "2027-06-14", "2028-06-13")]
    [InlineData("2027-06-13", "2026-06-14", "2027-06-13")]
    public void Contract_year_runs_from_start_anniversary(string day, string from, string to)
    {
        var (f, t) = AssetCareService.ContractYear(C(new DateTime(2026, 6, 14)), DateTime.Parse(day));
        Assert.Equal(DateTime.Parse(from), f);
        Assert.Equal(DateTime.Parse(to), t);
    }

    [Fact]
    public void In_force_only_when_active_and_within_dates()
    {
        var c = C(new DateTime(2026, 1, 1), new DateTime(2026, 12, 31));
        Assert.True(AssetCareService.IsInForce(c, new DateTime(2026, 12, 31)));
        Assert.False(AssetCareService.IsInForce(c, new DateTime(2027, 1, 1)));
        c.Status = ContractStatus.Draft;
        Assert.False(AssetCareService.IsInForce(c, new DateTime(2026, 6, 1)));
    }
}

public class PaymentScheduleTests
{
    [Fact]
    public void Items_split_subtotal_and_last_item_takes_remainder()
    {
        var c = new Contract { Id = 1, SubTotal = 1_000_000, StartDate = new DateTime(2026, 1, 1), EndDate = new DateTime(2026, 12, 31) };
        var p = new ContractPaymentPlan { Periods = 3, CycleMonths = 4, FirstBillingDate = new DateTime(2026, 1, 1), InvoiceLeadDays = 5, DueDays = 15 };
        var items = PaymentPlanService.BuildItems(c, p);
        Assert.Equal(3, items.Count);
        Assert.Equal(c.SubTotal, items.Sum(i => i.Amount));
        Assert.Equal(333_334, items[^1].Amount);
        Assert.Equal(new DateTime(2026, 5, 1), items[1].PeriodFrom);
        Assert.Equal(new DateTime(2026, 12, 31), items[^1].PeriodTo);
        Assert.Equal(new DateTime(2025, 12, 27), items[0].BillingDate);
        Assert.Equal(items[0].BillingDate.AddDays(15), items[0].DueDate);
    }
}

public class CareIntervalTests
{
    [Fact]
    public void Own_interval_wins_then_shortest_rule_then_default()
    {
        var s = new CareSettings { DefaultDays = 60, Rules = new() { new CareRule { Rfm = RfmSegment.Champions, Days = 14 }, new CareRule { TierId = 5, Days = 30 }, new CareRule { TierId = 6, Days = 90 } } };
        Assert.Equal(7, s.IntervalFor(7, CustomerType.Customer, 5, RfmSegment.Champions));
        Assert.Equal(14, s.IntervalFor(null, CustomerType.Customer, 5, RfmSegment.Champions));
        Assert.Equal(30, s.IntervalFor(null, CustomerType.Partner, 5, null));
        Assert.Equal(60, s.IntervalFor(null, CustomerType.Customer, 6, null)); // quy tắc dài hơn mặc định không áp
        Assert.Null(s.IntervalFor(null, CustomerType.Prospect, null, null));
    }

    [Fact]
    public void Expense_defaults_manager_then_director_from_20m()
    {
        var p = new ApprovalPolicy();
        Assert.Single(p.LevelsFor(ApprovalKind.Expense, 1_000_000));
        Assert.Equal(2, p.LevelsFor(ApprovalKind.Expense, 20_000_000).Count);
    }
}

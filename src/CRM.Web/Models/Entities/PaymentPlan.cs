using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace CRM.Web.Models.Entities;

public enum PlanInvoiceMode
{
    [Display(Name = "Lập hoá đơn nháp (nhân viên phát hành)")] Draft = 1,
    [Display(Name = "Tự phát hành hoá đơn")] Issue = 2
}

public enum PlanReceiptMode
{
    [Display(Name = "Nhắc nhân viên ghi phiếu thu khi đến hạn")] Manual = 1,
    [Display(Name = "Tự ghi phiếu thu khi đến hạn (thu tự động / ủy nhiệm chi)")] Auto = 2
}

/// <summary>
/// Lịch thanh toán tự động của hợp đồng (vd. ký 12 tháng → 12 kỳ): mỗi kỳ đến ngày lập thì tự lập / phát hành hoá đơn, gửi đề nghị thanh toán,
/// nhắc trước hạn, nhắc quá hạn và ghi / nhắc phiếu thu.
/// </summary>
public class ContractPaymentPlan
{
    public int Id { get; set; }
    public int ContractId { get; set; }
    public Contract? Contract { get; set; }
    [Display(Name = "Đang chạy")] public bool IsActive { get; set; } = true;
    [Range(1, 120, ErrorMessage = "Số kỳ từ 1 đến 120")][Display(Name = "Số kỳ")] public int Periods { get; set; } = 12;
    [Range(1, 12, ErrorMessage = "Chu kỳ từ 1 đến 12 tháng")][Display(Name = "Chu kỳ (tháng)")] public int CycleMonths { get; set; } = 1;
    [Display(Name = "Ngày bắt đầu kỳ 1")] public DateTime FirstBillingDate { get; set; } = DateTime.Today;
    /// <summary>Lập hoá đơn trước đầu kỳ N ngày</summary>
    [Range(0, 60)][Display(Name = "Lập hoá đơn trước đầu kỳ (ngày)")] public int InvoiceLeadDays { get; set; }
    [Range(0, 180)][Display(Name = "Hạn thanh toán sau ngày lập (ngày)")] public int DueDays { get; set; } = 15;
    [Display(Name = "Hoá đơn")] public PlanInvoiceMode InvoiceMode { get; set; } = PlanInvoiceMode.Draft;
    /// <summary>Gửi email đề nghị thanh toán (kèm hoá đơn) cho khách khi hoá đơn được phát hành</summary>
    [Display(Name = "Gửi đề nghị thanh toán qua email")] public bool SendRequest { get; set; } = true;
    [Range(0, 60)][Display(Name = "Nhắc khách trước hạn (ngày, 0 = không)")] public int RemindBeforeDays { get; set; } = 3;
    [Display(Name = "Gửi thông báo quá hạn cho khách")] public bool RemindOverdue { get; set; } = true;
    [Display(Name = "Phiếu thu")] public PlanReceiptMode ReceiptMode { get; set; } = PlanReceiptMode.Manual;
    [StringLength(100)][Display(Name = "Phương thức thu tự động")] public string? AutoReceiptMethod { get; set; }
    [Display(Name = "Gửi phiếu thu cho khách qua email")] public bool SendReceipt { get; set; } = true;
    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? UpdatedAt { get; set; }
    public ICollection<PaymentScheduleItem> Items { get; set; } = new List<PaymentScheduleItem>();
}

/// <summary>Một kỳ thanh toán của lịch</summary>
public class PaymentScheduleItem
{
    public int Id { get; set; }
    public int PlanId { get; set; }
    public ContractPaymentPlan? Plan { get; set; }
    public int ContractId { get; set; }
    public int Seq { get; set; }
    public DateTime PeriodFrom { get; set; }
    public DateTime PeriodTo { get; set; }
    /// <summary>Ngày lập hoá đơn</summary>
    public DateTime BillingDate { get; set; }
    public DateTime DueDate { get; set; }
    /// <summary>Số tiền trước thuế của kỳ</summary>
    [Column(TypeName = "decimal(18,0)")] public decimal Amount { get; set; }
    /// <summary>Hoá đơn đã lập cho kỳ (không ràng buộc khóa ngoại để vẫn giữ lịch khi hoá đơn nháp bị xóa)</summary>
    public int? InvoiceId { get; set; }
    public bool Skipped { get; set; }
    public DateTime? RequestSentAt { get; set; }
    public DateTime? ReminderSentAt { get; set; }
    public DateTime? OverdueRemindedAt { get; set; }
    public DateTime? ReceiptSentAt { get; set; }
}

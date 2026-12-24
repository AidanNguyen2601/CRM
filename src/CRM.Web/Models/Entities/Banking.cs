using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace CRM.Web.Models.Entities;

public enum BankTxStatus
{
    /// <summary>Chưa tìm được hoá đơn / khách hàng phù hợp</summary>
    [Display(Name = "Chưa khớp")] Unmatched = 1,
    /// <summary>Hệ thống gợi ý hoá đơn / khách hàng, chờ xác nhận</summary>
    [Display(Name = "Có gợi ý")] Suggested = 2,
    /// <summary>Đã ghi phiếu thu</summary>
    [Display(Name = "Đã ghi phiếu thu")] Recorded = 3,
    /// <summary>Không phải tiền khách trả (lãi, hoàn tiền, chuyển nội bộ...)</summary>
    [Display(Name = "Bỏ qua")] Ignored = 4
}

/// <summary>Một lần nhập file sao kê ngân hàng</summary>
public class BankStatement
{
    public int Id { get; set; }
    [Required, StringLength(255)] public string FileName { get; set; } = string.Empty;
    /// <summary>Tài khoản / ngân hàng (người nhập ghi chú, vd. "VCB 0071001234567")</summary>
    [StringLength(100)][Display(Name = "Tài khoản ngân hàng")] public string? BankAccount { get; set; }
    public DateTime? FromDate { get; set; }
    public DateTime? ToDate { get; set; }
    /// <summary>Số dòng tiền vào đã nhập (bỏ dòng trùng với lần nhập trước)</summary>
    public int LineCount { get; set; }
    /// <summary>Số dòng trùng với sao kê đã nhập trước đó (không nhập lại)</summary>
    public int DuplicateCount { get; set; }
    public int? ImportedById { get; set; }
    public DateTime ImportedAt { get; set; } = DateTime.Now;
    public List<BankTransaction> Transactions { get; set; } = new();
}

/// <summary>
/// Một giao dịch tiền vào trên sao kê. Hệ thống đọc nội dung chuyển khoản / tên người chuyển để gợi ý hoá đơn hoặc khách hàng;
/// người dùng xác nhận thì ghi phiếu thu (PaymentId). Không ràng buộc khóa ngoại tới hoá đơn / phiếu thu để xóa phiếu thu không bị chặn.
/// </summary>
public class BankTransaction
{
    public int Id { get; set; }
    public int StatementId { get; set; }
    public BankStatement? Statement { get; set; }

    [Display(Name = "Ngày giao dịch")] public DateTime TxDate { get; set; }
    [Column(TypeName = "decimal(18,0)")][Display(Name = "Số tiền")] public decimal Amount { get; set; }
    [StringLength(500)][Display(Name = "Nội dung")] public string? Description { get; set; }
    [StringLength(100)][Display(Name = "Số tham chiếu")] public string? Reference { get; set; }
    [StringLength(200)][Display(Name = "Người chuyển")] public string? PayerName { get; set; }
    [StringLength(50)][Display(Name = "Tài khoản người chuyển")] public string? PayerAccount { get; set; }
    /// <summary>Dấu vân tay ngày + số tiền + tham chiếu + nội dung: chặn nhập trùng khi nhập lại sao kê chồng kỳ</summary>
    [Required, StringLength(64)] public string Fingerprint { get; set; } = string.Empty;

    public BankTxStatus Status { get; set; } = BankTxStatus.Unmatched;
    /// <summary>Hoá đơn / khách hàng được gợi ý (hoặc đã chọn khi ghi phiếu thu)</summary>
    public int? InvoiceId { get; set; }
    public int? CustomerId { get; set; }
    /// <summary>Độ tin cậy của gợi ý 0–100</summary>
    public int MatchScore { get; set; }
    [StringLength(300)] public string? MatchNote { get; set; }
    public int? PaymentId { get; set; }
    public int? ProcessedById { get; set; }
    public DateTime? ProcessedAt { get; set; }
}

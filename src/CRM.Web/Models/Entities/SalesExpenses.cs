using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace CRM.Web.Models.Entities;

public enum ExpenseCategory
{
    [Display(Name = "Tiếp khách")] Entertainment = 1,
    [Display(Name = "Đi lại")] Travel = 2,
    [Display(Name = "Lưu trú")] Lodging = 3,
    [Display(Name = "Quà tặng")] Gift = 4,
    [Display(Name = "Hội nghị / sự kiện")] Event = 5,
    [Display(Name = "Tài liệu / quảng cáo")] Marketing = 6,
    [Display(Name = "Khác")] Other = 9
}

public enum ExpenseStatus
{
    [Display(Name = "Nháp")] Draft = 1,
    [Display(Name = "Chờ duyệt")] Submitted = 2,
    [Display(Name = "Đã duyệt")] Approved = 3,
    [Display(Name = "Từ chối")] Rejected = 4,
    [Display(Name = "Đã thanh toán")] Paid = 5
}

/// <summary>Chi phí bán hàng do nhân viên chi (tiếp khách, đi lại, quà tặng…), gắn khách / cơ hội / hợp đồng; duyệt qua luồng nhiều cấp rồi thanh toán</summary>
public class Expense : IOwned
{
    public int Id { get; set; }
    [Required, StringLength(30)][Display(Name = "Số phiếu")] public string Number { get; set; } = string.Empty;
    /// <summary>Người chi (được hoàn tiền)</summary>
    [Display(Name = "Người chi")] public int? OwnerId { get; set; }
    public AppUser? Owner { get; set; }
    [DataType(DataType.Date)][Display(Name = "Ngày chi")] public DateTime ExpenseDate { get; set; } = DateTime.Today;
    [Display(Name = "Loại chi phí")] public ExpenseCategory Category { get; set; } = ExpenseCategory.Entertainment;
    [Column(TypeName = "decimal(18,0)")][Range(1000, 10_000_000_000, ErrorMessage = "Số tiền từ 1.000 đ")][Display(Name = "Số tiền")] public decimal Amount { get; set; }
    [Required(ErrorMessage = "Vui lòng nhập nội dung chi"), StringLength(500)][Display(Name = "Nội dung")] public string Description { get; set; } = string.Empty;
    [Display(Name = "Khách hàng")] public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    /// <summary>Cơ hội / hợp đồng liên quan (không ràng buộc khóa ngoại)</summary>
    [Display(Name = "Cơ hội")] public int? OpportunityId { get; set; }
    [Display(Name = "Hợp đồng")] public int? ContractId { get; set; }
    public ExpenseStatus Status { get; set; } = ExpenseStatus.Draft;
    public DateTime? SubmittedAt { get; set; }
    public DateTime? DecidedAt { get; set; }
    [StringLength(500)] public string? RejectReason { get; set; }
    public DateTime? PaidAt { get; set; }
    public int? PaidById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    [NotMapped] public bool IsEditable => Status is ExpenseStatus.Draft or ExpenseStatus.Rejected;
}

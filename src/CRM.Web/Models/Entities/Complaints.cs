using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace CRM.Web.Models.Entities;

public enum ComplaintCategory
{
    [Display(Name = "Chất lượng sản phẩm")] ProductQuality = 1,
    [Display(Name = "Giao hàng / lắp đặt")] Delivery = 2,
    [Display(Name = "Dịch vụ / thái độ")] Service = 3,
    [Display(Name = "Sai giá / hoá đơn")] Billing = 4,
    [Display(Name = "Bảo hành / sửa chữa")] Warranty = 5,
    [Display(Name = "Khác")] Other = 9
}

public enum ComplaintStatus
{
    [Display(Name = "Mới")] New = 1,
    [Display(Name = "Đang xử lý")] InProgress = 2,
    [Display(Name = "Đã giải quyết")] Resolved = 3,
    [Display(Name = "Không chấp nhận")] Rejected = 4,
    [Display(Name = "Đã đóng")] Closed = 5
}

public enum ComplaintSeverity
{
    [Display(Name = "Thấp")] Low = 1,
    [Display(Name = "Trung bình")] Medium = 2,
    [Display(Name = "Nghiêm trọng")] High = 3
}

public enum ComplaintResolution
{
    [Display(Name = "Chưa chọn")] None = 0,
    [Display(Name = "Đổi hàng / thiết bị")] Replace = 1,
    [Display(Name = "Sửa chữa")] Repair = 2,
    [Display(Name = "Hoàn tiền")] Refund = 3,
    [Display(Name = "Bù voucher / giảm giá")] Compensation = 4,
    [Display(Name = "Giải thích / xin lỗi")] Explain = 5
}

/// <summary>Khiếu nại của khách: gắn hoá đơn / thiết bị / phiếu hỗ trợ, xử lý bằng đổi hàng, sửa chữa, hoàn tiền (phiếu chi) hoặc bù voucher</summary>
public class Complaint : IOwned
{
    public int Id { get; set; }
    [Required, StringLength(30)][Display(Name = "Số khiếu nại")] public string Number { get; set; } = string.Empty;
    [Required(ErrorMessage = "Vui lòng chọn khách hàng")][Display(Name = "Khách hàng")] public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    [Display(Name = "Người liên hệ")] public int? ContactId { get; set; }
    [Display(Name = "Hoá đơn")] public int? InvoiceId { get; set; }
    [Display(Name = "Thiết bị")] public int? AssetId { get; set; }
    [Display(Name = "Sản phẩm")] public int? ProductId { get; set; }
    /// <summary>Phiếu hỗ trợ gốc (chuyển thành khiếu nại)</summary>
    public int? TicketId { get; set; }
    [Required(ErrorMessage = "Vui lòng nhập nội dung khiếu nại"), StringLength(200)][Display(Name = "Tiêu đề")] public string Subject { get; set; } = string.Empty;
    [StringLength(4000)][Display(Name = "Nội dung khiếu nại")] public string? Description { get; set; }
    [Display(Name = "Loại khiếu nại")] public ComplaintCategory Category { get; set; } = ComplaintCategory.ProductQuality;
    [Display(Name = "Mức độ")] public ComplaintSeverity Severity { get; set; } = ComplaintSeverity.Medium;
    [Display(Name = "Trạng thái")] public ComplaintStatus Status { get; set; } = ComplaintStatus.New;
    [DataType(DataType.Date)][Display(Name = "Hạn xử lý")] public DateTime DueDate { get; set; } = DateTime.Today.AddDays(7);
    [StringLength(500)][Display(Name = "Nguyên nhân gốc")] public string? RootCause { get; set; }
    [Display(Name = "Hướng xử lý")] public ComplaintResolution Resolution { get; set; }
    [StringLength(2000)][Display(Name = "Kết quả xử lý")] public string? ResolutionNote { get; set; }
    /// <summary>Voucher bù cho khách</summary>
    public int? VoucherId { get; set; }
    /// <summary>Thiết bị mới thay cho thiết bị lỗi</summary>
    public int? ReplacementAssetId { get; set; }
    [Display(Name = "Người xử lý")] public int? OwnerId { get; set; }
    public AppUser? Owner { get; set; }
    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? ResolvedAt { get; set; }
    /// <summary>Đã nhắc quá hạn xử lý</summary>
    public DateTime? OverdueNotifiedAt { get; set; }

    [NotMapped] public bool IsOpen => Status is ComplaintStatus.New or ComplaintStatus.InProgress;
    public List<ComplaintLine> Lines { get; set; } = new();
}

/// <summary>Hàng khách trả / đổi trong khiếu nại (lấy từ dòng hoá đơn)</summary>
public class ComplaintLine
{
    public int Id { get; set; }
    public int ComplaintId { get; set; }
    public Complaint? Complaint { get; set; }
    public int? InvoiceLineId { get; set; }
    public int? ProductId { get; set; }
    [Required, StringLength(500)] public string Description { get; set; } = string.Empty;
    [Column(TypeName = "decimal(18,2)")] public decimal Quantity { get; set; }
    [Column(TypeName = "decimal(18,0)")] public decimal UnitPrice { get; set; }
    [Column(TypeName = "decimal(18,0)")] public decimal Amount { get; set; }
}

public enum RefundStatus
{
    [Display(Name = "Chờ duyệt")] Pending = 1,
    [Display(Name = "Đã duyệt – chờ chi")] Approved = 2,
    [Display(Name = "Đã chi")] Paid = 3,
    [Display(Name = "Đã huỷ")] Cancelled = 4
}

/// <summary>Phiếu chi hoàn tiền cho khách (từ khiếu nại); số tiền lớn đi qua luồng duyệt nhiều cấp</summary>
public class Refund
{
    public int Id { get; set; }
    [Required, StringLength(30)][Display(Name = "Số phiếu chi")] public string Number { get; set; } = string.Empty;
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public int? ComplaintId { get; set; }
    public int? InvoiceId { get; set; }
    [Column(TypeName = "decimal(18,0)")][Range(1, 1_000_000_000_000)][Display(Name = "Số tiền hoàn")] public decimal Amount { get; set; }
    [StringLength(100)][Display(Name = "Phương thức")] public string? Method { get; set; }
    [StringLength(100)][Display(Name = "Số chứng từ / UNC")] public string? Reference { get; set; }
    [StringLength(500)][Display(Name = "Lý do")] public string? Reason { get; set; }
    public RefundStatus Status { get; set; } = RefundStatus.Pending;
    public DateTime? PaidAt { get; set; }
    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace CRM.Web.Models.Entities;

// ================== Khuyến mãi & voucher ==================

public enum DiscountKind
{
    [Display(Name = "Giảm theo %")] Percent = 1,
    [Display(Name = "Giảm số tiền")] Amount = 2
}

public enum RedemptionStatus
{
    /// <summary>Đã áp vào báo giá / hoá đơn nháp – giữ lượt dùng</summary>
    [Display(Name = "Đang giữ chỗ")] Reserved = 1,
    /// <summary>Báo giá được chấp nhận / hoá đơn đã phát hành</summary>
    [Display(Name = "Đã dùng")] Used = 2
}

/// <summary>Chương trình khuyến mãi: mức giảm, điều kiện, thời gian, giới hạn lượt dùng</summary>
public class Promotion
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Vui lòng nhập tên chương trình"), StringLength(150)][Display(Name = "Tên chương trình")] public string Name { get; set; } = string.Empty;
    [StringLength(500)][Display(Name = "Mô tả")] public string? Description { get; set; }
    [Display(Name = "Hình thức giảm")] public DiscountKind Kind { get; set; } = DiscountKind.Percent;
    /// <summary>% giảm (Percent) hoặc số tiền giảm (Amount)</summary>
    [Column(TypeName = "decimal(18,2)")][Display(Name = "Mức giảm")] public decimal Value { get; set; }
    /// <summary>Giảm tối đa (chỉ với giảm theo %); 0 = không giới hạn</summary>
    [Column(TypeName = "decimal(18,0)")][Display(Name = "Giảm tối đa")] public decimal MaxDiscount { get; set; }
    /// <summary>Giá trị đơn tối thiểu (tiền hàng sau chiết khấu, trước thuế)</summary>
    [Column(TypeName = "decimal(18,0)")][Display(Name = "Đơn tối thiểu")] public decimal MinOrder { get; set; }
    [DataType(DataType.Date)][Display(Name = "Từ ngày")] public DateTime StartDate { get; set; } = DateTime.Today;
    [DataType(DataType.Date)][Display(Name = "Đến ngày")] public DateTime? EndDate { get; set; }
    /// <summary>Tổng số lượt dùng của cả chương trình; null = không giới hạn</summary>
    [Display(Name = "Tổng lượt dùng tối đa")] public int? UsageLimit { get; set; }
    [Display(Name = "Số lượt mỗi khách")] public int PerCustomerLimit { get; set; } = 1;
    /// <summary>Hạn dùng của voucher cá nhân kể từ ngày phát (ngày)</summary>
    [Display(Name = "Hạn voucher cá nhân (ngày)")] public int ValidDays { get; set; } = 30;
    [Display(Name = "Đang áp dụng")] public bool IsActive { get; set; } = true;
    /// <summary>Số điểm thưởng khách cần để đổi lấy một voucher cá nhân của chương trình; null / 0 = không đổi bằng điểm</summary>
    [Range(0, 1_000_000)][Display(Name = "Đổi bằng điểm thưởng")] public int? PointsCost { get; set; }
    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    public bool IsRunning(DateTime today) => IsActive && StartDate.Date <= today && (EndDate == null || EndDate.Value.Date >= today);
}

/// <summary>
/// Mã voucher: mã chung (CustomerId trống – nhiều khách dùng tới khi hết lượt) hoặc mã cá nhân phát cho một khách
/// (thủ công, hàng loạt theo phân khúc, hoặc từ bước "Tặng voucher" của hành trình).
/// </summary>
public class Voucher
{
    public int Id { get; set; }
    public int PromotionId { get; set; }
    public Promotion? Promotion { get; set; }
    [Required, StringLength(30)][Display(Name = "Mã voucher")] public string Code { get; set; } = string.Empty;
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    [Display(Name = "Hạn dùng")] public DateTime? ExpiresAt { get; set; }
    /// <summary>Hành trình đã phát voucher (để chèn mã vào email của chính hành trình đó)</summary>
    public int? SourceJourneyId { get; set; }
    /// <summary>Thu hồi: không dùng được nữa</summary>
    public bool IsRevoked { get; set; }
    /// <summary>Số điểm khách đã đổi để lấy voucher (0 = được tặng); thu hồi khi chưa dùng thì hoàn điểm</summary>
    public int PointsSpent { get; set; }
    public int? CreatedById { get; set; }
    public DateTime IssuedAt { get; set; } = DateTime.Now;
}

/// <summary>Một lượt dùng voucher trên báo giá hoặc hoá đơn</summary>
public class VoucherRedemption
{
    public int Id { get; set; }
    public int VoucherId { get; set; }
    public Voucher? Voucher { get; set; }
    public int? CustomerId { get; set; }
    public int? QuoteId { get; set; }
    public int? InvoiceId { get; set; }
    [Column(TypeName = "decimal(18,0)")] public decimal Amount { get; set; }
    public RedemptionStatus Status { get; set; } = RedemptionStatus.Reserved;
    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? UsedAt { get; set; }
}

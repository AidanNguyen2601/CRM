using System.ComponentModel.DataAnnotations;

namespace CRM.Web.Models.Entities;

/// <summary>Khóa truy cập API (REST /api/v1). Khóa hoạt động với quyền và vùng dữ liệu của người dùng gắn với khóa.
/// Chỉ lưu băm SHA-256 của khóa; khóa đầy đủ chỉ hiện một lần khi tạo.</summary>
public class ApiKey
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Vui lòng nhập tên khóa"), StringLength(100)]
    [Display(Name = "Tên khóa")] public string Name { get; set; } = string.Empty;
    /// <summary>Phần đầu khóa hiển thị để nhận diện (vd. crm_ab12cd34)</summary>
    [Required, StringLength(20)] public string Prefix { get; set; } = string.Empty;
    [Required, StringLength(64)] public string KeyHash { get; set; } = string.Empty;
    /// <summary>Người dùng mà khóa đại diện (quyền + vùng dữ liệu)</summary>
    [Display(Name = "Chạy với quyền của")] public int UserId { get; set; }
    public AppUser? User { get; set; }
    /// <summary>Cho phép ghi (tạo / sửa); false = chỉ đọc</summary>
    [Display(Name = "Cho phép ghi")] public bool CanWrite { get; set; }
    [Display(Name = "Đang dùng")] public bool IsActive { get; set; } = true;
    [Display(Name = "Hết hạn")] public DateTime? ExpiresAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
    [StringLength(50)] public string? LastUsedIp { get; set; }
    public long UsageCount { get; set; }
    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>Đăng ký webhook: gửi sự kiện nghiệp vụ (JSON, ký HMAC-SHA256) tới hệ thống bên ngoài</summary>
public class WebhookSubscription
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Vui lòng nhập tên"), StringLength(100)]
    [Display(Name = "Tên")] public string Name { get; set; } = string.Empty;
    [Required(ErrorMessage = "Vui lòng nhập địa chỉ nhận"), StringLength(500)]
    [Display(Name = "Địa chỉ nhận (URL)")] public string Url { get; set; } = string.Empty;
    /// <summary>Khóa ký (đã mã hoá bằng Data Protection)</summary>
    [StringLength(1000)] public string Secret { get; set; } = string.Empty;
    /// <summary>Danh sách sự kiện, phân cách dấu phẩy; "*" = mọi sự kiện</summary>
    [StringLength(1000)] public string Events { get; set; } = "*";
    [Display(Name = "Đang dùng")] public bool IsActive { get; set; } = true;
    /// <summary>Số lần gửi thất bại liên tiếp (tự tắt khi quá ngưỡng)</summary>
    public int FailCount { get; set; }
    public DateTime? LastSuccessAt { get; set; }
    public DateTime? LastFailureAt { get; set; }
    [StringLength(500)] public string? LastError { get; set; }
    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

public enum WebhookDeliveryStatus
{
    [Display(Name = "Chờ gửi")] Pending = 1,
    [Display(Name = "Thành công")] Success = 2,
    [Display(Name = "Thất bại")] Failed = 3
}

/// <summary>Một lần gửi sự kiện tới webhook (hàng đợi + lịch sử, thử lại theo lịch lùi dần)</summary>
public class WebhookDelivery
{
    public long Id { get; set; }
    public int SubscriptionId { get; set; }
    public WebhookSubscription? Subscription { get; set; }
    [Required, StringLength(60)] public string Event { get; set; } = string.Empty;
    [StringLength(30)] public string? EntityType { get; set; }
    public int? EntityId { get; set; }
    public string Payload { get; set; } = string.Empty;
    public WebhookDeliveryStatus Status { get; set; } = WebhookDeliveryStatus.Pending;
    public int Attempts { get; set; }
    public DateTime? NextAttemptAt { get; set; }
    public int? ResponseCode { get; set; }
    [StringLength(1000)] public string? ResponseBody { get; set; }
    [StringLength(500)] public string? Error { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? DeliveredAt { get; set; }
}

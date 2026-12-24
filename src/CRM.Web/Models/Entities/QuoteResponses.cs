using System.ComponentModel.DataAnnotations;

namespace CRM.Web.Models.Entities;

/// <summary>Khách chấp nhận / từ chối báo giá trực tuyến trên cổng khách hàng (bằng chứng ký: họ tên, chữ ký tay, OTP email, IP)</summary>
public class QuoteResponse
{
    public int Id { get; set; }
    public int QuoteId { get; set; }
    public Quote? Quote { get; set; }
    public int ContactId { get; set; }
    public bool Accepted { get; set; }
    /// <summary>Họ tên người ký gõ lại khi chấp nhận</summary>
    [StringLength(150)] public string? SignerName { get; set; }
    [StringLength(150)] public string? SignerTitle { get; set; }
    /// <summary>File ảnh chữ ký tay (lưu trong tài liệu đính kèm của báo giá)</summary>
    public int? SignatureAttachmentId { get; set; }
    /// <summary>Đã xác nhận bằng mã OTP gửi tới email người liên hệ</summary>
    public bool OtpVerified { get; set; }
    [StringLength(1000)] public string? Reason { get; set; }
    /// <summary>Số tiền báo giá tại thời điểm khách phản hồi</summary>
    [System.ComponentModel.DataAnnotations.Schema.Column(TypeName = "decimal(18,0)")] public decimal Total { get; set; }
    [StringLength(64)] public string? IpAddress { get; set; }
    [StringLength(300)] public string? UserAgent { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

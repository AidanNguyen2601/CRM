using System.ComponentModel.DataAnnotations;

namespace CRM.Web.Models.Entities;

/// <summary>Mục đích xử lý dữ liệu cá nhân cần sự đồng ý của chủ thể</summary>
public enum ConsentPurpose
{
    [Display(Name = "Xử lý dữ liệu để tư vấn, chăm sóc")] DataProcessing = 1,
    [Display(Name = "Nhận email tiếp thị")] EmailMarketing = 2,
    [Display(Name = "Nhận SMS / Zalo tiếp thị")] SmsMarketing = 3,
    [Display(Name = "Nhận cuộc gọi tiếp thị")] PhoneMarketing = 4,
    [Display(Name = "Chia sẻ cho bên thứ ba")] ThirdParty = 5
}

public enum ConsentSource
{
    [Display(Name = "Nhân viên ghi nhận")] Manual = 1,
    [Display(Name = "Form website")] WebForm = 2,
    [Display(Name = "Từ chối nhận tin qua email")] Unsubscribe = 3,
    [Display(Name = "Cổng khách hàng")] Portal = 4,
    [Display(Name = "API")] Api = 5,
    [Display(Name = "Yêu cầu của chủ thể dữ liệu")] Request = 6
}

/// <summary>Nhật ký đồng ý / rút lại đồng ý (không sửa, không xóa – làm bằng chứng). Trạng thái hiện tại = bản ghi mới nhất theo mục đích.</summary>
public class ConsentRecord
{
    public long Id { get; set; }
    /// <summary>Contact / Lead / Customer</summary>
    [Required, StringLength(20)] public string SubjectType { get; set; } = string.Empty;
    public int SubjectId { get; set; }
    /// <summary>Email tại thời điểm ghi nhận (đối chiếu từ chối nhận tin theo địa chỉ)</summary>
    [StringLength(150)] public string? Email { get; set; }
    public ConsentPurpose Purpose { get; set; }
    public bool Granted { get; set; }
    public ConsentSource Source { get; set; } = ConsentSource.Manual;
    [StringLength(500)] public string? Evidence { get; set; }
    [StringLength(50)] public string? Ip { get; set; }
    public int? RecordedById { get; set; }
    public DateTime RecordedAt { get; set; } = DateTime.Now;
}

public enum DsrType
{
    [Display(Name = "Xem / nhận bản sao dữ liệu")] Access = 1,
    [Display(Name = "Chỉnh sửa dữ liệu")] Rectify = 2,
    [Display(Name = "Xóa dữ liệu")] Erase = 3,
    [Display(Name = "Hạn chế xử lý")] Restrict = 4,
    [Display(Name = "Rút lại sự đồng ý")] Withdraw = 5,
    [Display(Name = "Phản đối xử lý")] Object = 6
}

public enum DsrStatus
{
    [Display(Name = "Mới tiếp nhận")] New = 1,
    [Display(Name = "Đang xử lý")] InProgress = 2,
    [Display(Name = "Hoàn thành")] Completed = 3,
    [Display(Name = "Từ chối")] Rejected = 4
}

/// <summary>Yêu cầu của chủ thể dữ liệu (xem, sửa, xóa, rút đồng ý...) – theo dõi hạn xử lý</summary>
public class DataSubjectRequest
{
    public int Id { get; set; }
    [StringLength(30)] public string Number { get; set; } = string.Empty;
    [Display(Name = "Loại yêu cầu")] public DsrType Type { get; set; } = DsrType.Access;
    [Display(Name = "Trạng thái")] public DsrStatus Status { get; set; } = DsrStatus.New;
    /// <summary>Contact / Lead / Customer (trống = chưa xác định được trong hệ thống)</summary>
    [StringLength(20)] public string? SubjectType { get; set; }
    public int? SubjectId { get; set; }
    [Required(ErrorMessage = "Vui lòng nhập tên người yêu cầu"), StringLength(200)]
    [Display(Name = "Người yêu cầu")] public string RequesterName { get; set; } = string.Empty;
    [StringLength(150)][Display(Name = "Email liên hệ")] public string? RequesterEmail { get; set; }
    [StringLength(20)][Display(Name = "Điện thoại liên hệ")] public string? RequesterPhone { get; set; }
    [StringLength(50)][Display(Name = "Kênh tiếp nhận")] public string? Channel { get; set; }
    [StringLength(2000)][Display(Name = "Nội dung yêu cầu")] public string? Details { get; set; }
    [Display(Name = "Ngày tiếp nhận")] public DateTime ReceivedAt { get; set; } = DateTime.Now;
    [Display(Name = "Hạn xử lý")] public DateTime DueAt { get; set; } = DateTime.Now.AddDays(3);
    [Display(Name = "Người xử lý")] public int? AssignedToId { get; set; }
    public AppUser? AssignedTo { get; set; }
    [StringLength(2000)][Display(Name = "Kết quả xử lý")] public string? Resolution { get; set; }
    public DateTime? CompletedAt { get; set; }
    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

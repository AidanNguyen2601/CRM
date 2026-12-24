using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace CRM.Web.Models.Entities;

/// <summary>Loại việc cần duyệt theo luồng nhiều cấp dùng chung</summary>
public enum ApprovalKind
{
    [Display(Name = "Ký hợp đồng")] Contract = 1,
    [Display(Name = "Vượt hạn mức tín dụng")] CreditOverride = 2,
    [Display(Name = "Hoàn tiền khiếu nại")] Refund = 3,
    [Display(Name = "Chi phí bán hàng")] Expense = 4,
    [Display(Name = "Đơn mua hàng")] Purchase = 5
}

public enum ApprovalStatus
{
    [Display(Name = "Chờ duyệt")] Pending = 1,
    [Display(Name = "Đã duyệt")] Approved = 2,
    [Display(Name = "Từ chối")] Rejected = 3,
    [Display(Name = "Đã rút lại")] Cancelled = 4
}

public enum ApprovalStepStatus
{
    /// <summary>Chưa tới lượt (cấp trước chưa duyệt)</summary>
    [Display(Name = "Chưa tới lượt")] Waiting = 0,
    [Display(Name = "Chờ duyệt")] Pending = 1,
    [Display(Name = "Đã duyệt")] Approved = 2,
    [Display(Name = "Từ chối")] Rejected = 3,
    /// <summary>Đề nghị bị từ chối / rút lại trước khi tới cấp này</summary>
    [Display(Name = "Bỏ qua")] Skipped = 4
}

/// <summary>
/// Một đề nghị duyệt: gắn với chứng từ (EntityType + EntityId) và số tiền tại thời điểm gửi. Duyệt tuần tự qua các cấp (ApprovalStep);
/// chứng từ đổi số tiền sau khi gửi thì đề nghị không còn hiệu lực (phải gửi lại).
/// </summary>
public class ApprovalRequest
{
    public int Id { get; set; }
    public ApprovalKind Kind { get; set; }
    [Required, StringLength(30)] public string EntityType { get; set; } = string.Empty;
    public int EntityId { get; set; }
    [Required, StringLength(300)] public string Title { get; set; } = string.Empty;
    [Column(TypeName = "decimal(18,0)")] public decimal Amount { get; set; }
    /// <summary>Đơn vị của chứng từ – để tìm quản lý duyệt cùng đơn vị / cấp trên</summary>
    public int BranchId { get; set; }
    [StringLength(1000)][Display(Name = "Lý do / giải trình")] public string? Reason { get; set; }
    public ApprovalStatus Status { get; set; } = ApprovalStatus.Pending;
    public int CurrentLevel { get; set; } = 1;
    public int? RequestedById { get; set; }
    public AppUser? RequestedBy { get; set; }
    public DateTime RequestedAt { get; set; } = DateTime.Now;
    public DateTime? DecidedAt { get; set; }
    public List<ApprovalStep> Steps { get; set; } = new();
}

/// <summary>Một cấp duyệt: theo vai trò (quản lý cùng đơn vị / cấp trên, quản trị) hoặc một người cụ thể</summary>
public class ApprovalStep
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public ApprovalRequest? Request { get; set; }
    public int Level { get; set; }
    [StringLength(100)] public string? Label { get; set; }
    [StringLength(20)] public string? ApproverRole { get; set; }
    public int? ApproverUserId { get; set; }
    public ApprovalStepStatus Status { get; set; }
    public int? DecidedById { get; set; }
    public DateTime? DecidedAt { get; set; }
    [StringLength(1000)] public string? Comment { get; set; }
}

/// <summary>Uỷ quyền duyệt khi vắng mặt: trong khoảng ngày, người được uỷ quyền duyệt thay các việc của người uỷ quyền</summary>
public class ApprovalDelegation
{
    public int Id { get; set; }
    public int FromUserId { get; set; }
    public AppUser? FromUser { get; set; }
    public int ToUserId { get; set; }
    public AppUser? ToUser { get; set; }
    [DataType(DataType.Date)][Display(Name = "Từ ngày")] public DateTime FromDate { get; set; } = DateTime.Today;
    [DataType(DataType.Date)][Display(Name = "Đến ngày")] public DateTime ToDate { get; set; } = DateTime.Today.AddDays(7);
    [StringLength(300)][Display(Name = "Ghi chú")] public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

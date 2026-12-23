using System.ComponentModel.DataAnnotations;

namespace CRM.Web.Models.Entities;

// ================== Bản đồ quan hệ (B2B) ==================

/// <summary>Vai trò trong quyết định mua hàng</summary>
public enum BuyingRole
{
    [Display(Name = "Người quyết định")] DecisionMaker = 1,
    [Display(Name = "Người duyệt ngân sách")] EconomicBuyer = 2,
    [Display(Name = "Người ảnh hưởng")] Influencer = 3,
    [Display(Name = "Người ủng hộ nội bộ")] Champion = 4,
    [Display(Name = "Người đánh giá kỹ thuật")] TechnicalEvaluator = 5,
    [Display(Name = "Người sử dụng")] EndUser = 6,
    [Display(Name = "Người gác cổng")] Gatekeeper = 7
}

/// <summary>Thái độ với mình (nhà cung cấp)</summary>
public enum ContactAttitude
{
    [Display(Name = "Ủng hộ")] Supporter = 1,
    [Display(Name = "Trung lập")] Neutral = 2,
    [Display(Name = "Phản đối")] Opponent = 3
}

/// <summary>Người liên hệ tham gia hội đồng mua hàng của một cơ hội</summary>
public class OpportunityContact
{
    public int Id { get; set; }
    public int OpportunityId { get; set; }
    public Opportunity? Opportunity { get; set; }
    public int ContactId { get; set; }
    public Contact? Contact { get; set; }
    [Display(Name = "Vai trò")] public BuyingRole Role { get; set; } = BuyingRole.Influencer;
    [Display(Name = "Thái độ")] public ContactAttitude Attitude { get; set; } = ContactAttitude.Neutral;
    /// <summary>Mức ảnh hưởng tới quyết định: 1 thấp – 3 cao</summary>
    [Display(Name = "Mức ảnh hưởng")] public int Influence { get; set; } = 2;
    [StringLength(300)][Display(Name = "Ghi chú")] public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

// ================== Hành trình khách hàng tự động ==================

public enum JourneyStatus
{
    [Display(Name = "Nháp")] Draft = 1,
    [Display(Name = "Đang chạy")] Active = 2,
    [Display(Name = "Tạm dừng")] Paused = 3
}

/// <summary>Cách đưa đối tượng vào hành trình</summary>
public enum JourneyEntry
{
    [Display(Name = "Phân khúc (tự cập nhật)")] Segment = 1,
    [Display(Name = "Có lead mới")] LeadCreated = 2,
    [Display(Name = "Khách hàng mới (ký hợp đồng đầu tiên)")] NewCustomer = 3,
    [Display(Name = "Sinh nhật người liên hệ")] ContactBirthday = 4,
    [Display(Name = "Hợp đồng sắp hết hạn")] ContractExpiring = 5,
    [Display(Name = "Khách lâu không mua")] NoPurchase = 6,
    [Display(Name = "Điểm thưởng sắp hết hạn")] PointsExpiring = 7,
    [Display(Name = "Sinh nhật khách hàng cá nhân")] CustomerBirthday = 8
}

public enum JourneyStepType
{
    [Display(Name = "Gửi email")] SendEmail = 1,
    [Display(Name = "Chờ")] Wait = 2,
    [Display(Name = "Điều kiện")] Condition = 3,
    [Display(Name = "Giao việc cho người phụ trách")] CreateTask = 4,
    [Display(Name = "Báo người phụ trách")] Notify = 5,
    [Display(Name = "Gắn nhãn")] AddTag = 6,
    /// <summary>Cộng điểm thưởng cho khách hàng (số điểm lưu ở JourneyStep.ConditionValue)</summary>
    [Display(Name = "Tặng điểm thưởng")] AddPoints = 7,
    /// <summary>Phát voucher cá nhân của một chương trình khuyến mãi (PromotionId lưu ở JourneyStep.ConditionValue)</summary>
    [Display(Name = "Tặng voucher")] AddVoucher = 8
}

public enum JourneyCondition
{
    [Display(Name = "Đã mở email gần nhất")] OpenedLastEmail = 1,
    [Display(Name = "Đã bấm liên kết trong email gần nhất")] ClickedLastEmail = 2,
    [Display(Name = "Có hoạt động mới từ khi vào hành trình")] HasActivity = 3,
    [Display(Name = "Có cơ hội đang mở")] HasOpenOpportunity = 4,
    [Display(Name = "Đã là khách hàng (có hợp đồng)")] IsCustomer = 5,
    [Display(Name = "Hạng thành viên từ mức chỉ định")] LoyaltyTierAtLeast = 6
}

/// <summary>Hành trình chăm sóc nhiều bước: email → chờ → điều kiện → giao việc ...</summary>
public class Journey
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Vui lòng nhập tên hành trình"), StringLength(150)]
    [Display(Name = "Tên hành trình")] public string Name { get; set; } = string.Empty;
    [StringLength(500)][Display(Name = "Mô tả")] public string? Description { get; set; }
    [Display(Name = "Trạng thái")] public JourneyStatus Status { get; set; } = JourneyStatus.Draft;
    [Display(Name = "Điều kiện vào")] public JourneyEntry Entry { get; set; } = JourneyEntry.Segment;
    /// <summary>Số ngày cho điều kiện vào (trước khi hết hạn / không mua / điểm hết hạn)</summary>
    [Display(Name = "Số ngày")] public int EntryDays { get; set; } = 30;
    /// <summary>Bộ lọc phân khúc (JSON JourneySegment)</summary>
    public string? SegmentJson { get; set; }
    [Display(Name = "Cho vào lại")] public bool AllowReentry { get; set; }
    [Display(Name = "Vào lại sau (ngày)")] public int ReentryDays { get; set; } = 90;
    /// <summary>Thoát khi lead chuyển đổi / khách có cơ hội thắng sau khi vào hành trình</summary>
    [Display(Name = "Thoát khi chuyển đổi")] public bool ExitOnConversion { get; set; } = true;
    public DateTime? ActivatedAt { get; set; }
    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? UpdatedAt { get; set; }
    public ICollection<JourneyStep> Steps { get; set; } = new List<JourneyStep>();
}

public class JourneyStep
{
    public int Id { get; set; }
    public int JourneyId { get; set; }
    public Journey? Journey { get; set; }
    /// <summary>Thứ tự bước (1, 2, 3...)</summary>
    public int Position { get; set; }
    public JourneyStepType Type { get; set; }
    [StringLength(300)] public string? Subject { get; set; }
    public string? Body { get; set; }
    public int WaitDays { get; set; }
    public int WaitHours { get; set; }
    public JourneyCondition? Condition { get; set; }
    /// <summary>Giá trị của điều kiện (vd. Id hạng thành viên); với bước "Tặng điểm thưởng" là số điểm tặng</summary>
    public int? ConditionValue { get; set; }
    /// <summary>Điều kiện sai thì nhảy tới bước này (0 / trống = kết thúc hành trình)</summary>
    public int? ElseGoto { get; set; }
    [StringLength(200)] public string? TaskTitle { get; set; }
    public int TaskDueDays { get; set; } = 1;
    public int? TagId { get; set; }
}

public enum EnrollmentStatus
{
    [Display(Name = "Đang trong hành trình")] Active = 1,
    [Display(Name = "Hoàn thành")] Completed = 2,
    [Display(Name = "Đã thoát")] Exited = 3
}

/// <summary>Một đối tượng (Lead / Contact / Customer) đang đi trong hành trình</summary>
public class JourneyEnrollment
{
    public int Id { get; set; }
    public int JourneyId { get; set; }
    public Journey? Journey { get; set; }
    [Required, StringLength(20)] public string SubjectType { get; set; } = string.Empty;
    public int SubjectId { get; set; }
    public int? CustomerId { get; set; }
    public EnrollmentStatus Status { get; set; } = EnrollmentStatus.Active;
    /// <summary>Bước sẽ chạy tiếp theo</summary>
    public int StepPosition { get; set; } = 1;
    public DateTime? NextRunAt { get; set; }
    public int? LastEmailId { get; set; }
    public DateTime EnrolledAt { get; set; } = DateTime.Now;
    public DateTime? FinishedAt { get; set; }
    [StringLength(200)] public string? ExitReason { get; set; }
}

/// <summary>Nhật ký thực hiện bước của từng đối tượng (thống kê theo bước)</summary>
public class JourneyLog
{
    public long Id { get; set; }
    public int EnrollmentId { get; set; }
    public int JourneyId { get; set; }
    public int? StepId { get; set; }
    public JourneyStepType? StepType { get; set; }
    public int? EmailMessageId { get; set; }
    [StringLength(300)] public string? Note { get; set; }
    public DateTime At { get; set; } = DateTime.Now;
}

// ================== Gợi ý bán thêm ==================

public enum UpsellActionType
{
    [Display(Name = "Bỏ qua")] Dismissed = 1,
    [Display(Name = "Đã tạo cơ hội")] OpportunityCreated = 2
}

/// <summary>Xử lý một gợi ý bán thêm (khách × sản phẩm): bỏ qua hoặc đã tạo cơ hội – ẩn gợi ý một thời gian</summary>
public class UpsellAction
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    /// <summary>Sản phẩm gợi ý (null = gợi ý "mua lại")</summary>
    public int? ProductId { get; set; }
    public UpsellActionType Action { get; set; }
    public int? OpportunityId { get; set; }
    public int? ById { get; set; }
    public DateTime At { get; set; } = DateTime.Now;
}

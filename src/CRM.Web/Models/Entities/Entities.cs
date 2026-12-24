using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace CRM.Web.Models.Entities;

/// <summary>Bản ghi có người phụ trách – dùng để phân quyền "Sales chỉ thấy dữ liệu của mình".</summary>
public interface IOwned
{
    int? OwnerId { get; set; }
}

/// <summary>Tài khoản người dùng hệ thống (nhân viên kinh doanh, quản lý...)</summary>
public class AppUser
{
    public int Id { get; set; }

    [Required, StringLength(50)]
    [Display(Name = "Tên đăng nhập")]
    public string Username { get; set; } = string.Empty;

    [Required, StringLength(150)]
    [Display(Name = "Họ và tên")]
    public string FullName { get; set; } = string.Empty;

    [StringLength(150)]
    [Display(Name = "Email")]
    public string? Email { get; set; }

    [Required, StringLength(500)]
    public string PasswordHash { get; set; } = string.Empty;

    [Required, StringLength(20)]
    [Display(Name = "Vai trò")]
    public string Role { get; set; } = AppRoles.Sales;

    [Display(Name = "Kích hoạt")]
    public bool IsActive { get; set; } = true;

    [Display(Name = "Đơn vị")]
    public int BranchId { get; set; }
    public Branch? Branch { get; set; }

    /// <summary>Cấu hình giao diện riêng (JSON, null = theo mặc định hệ thống)</summary>
    [StringLength(1000)]
    public string? UiPrefs { get; set; }

    public DateTime? LastLoginAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    // ---- Bảo mật đăng nhập ----
    /// <summary>Số lần đăng nhập sai liên tiếp</summary>
    public int FailedLoginCount { get; set; }
    /// <summary>Bị khóa tạm đến thời điểm này (đăng nhập sai quá số lần cho phép)</summary>
    public DateTime? LockoutUntil { get; set; }
    /// <summary>Xác thực 2 lớp bằng ứng dụng Authenticator (TOTP)</summary>
    public bool TwoFactorEnabled { get; set; }
    /// <summary>Khóa bí mật TOTP (Base32, đã mã hóa bằng Data Protection)</summary>
    [StringLength(500)]
    public string? TwoFactorSecret { get; set; }
    public DateTime? PasswordChangedAt { get; set; }
    /// <summary>Nhận thông báo qua email (ngoài chuông thông báo trong ứng dụng)</summary>
    [Display(Name = "Nhận thông báo qua email")]
    public bool EmailNotifications { get; set; }
}

public static class AppRoles
{
    public const string Admin = "Admin";
    public const string Manager = "Manager";
    public const string Sales = "Sales";
    /// <summary>Nhân viên chăm sóc khách hàng: xử lý mọi phiếu hỗ trợ; dữ liệu bán hàng chỉ thấy phần mình phụ trách (như Sales)</summary>
    public const string Support = "Support";

    public const string ManagerGroup = Admin + "," + Manager;
    /// <summary>Vai trò được xem / xử lý mọi phiếu hỗ trợ</summary>
    public const string SupportGroup = Admin + "," + Manager + "," + Support;
    public static readonly string[] All = { Admin, Manager, Sales, Support };

    public static string DisplayName(string role) => CRM.Web.Infrastructure.I18n.T(role switch
    {
        Admin => "Quản trị hệ thống",
        Manager => "Quản lý kinh doanh",
        Support => "Nhân viên chăm sóc khách hàng",
        _ => "Nhân viên kinh doanh"
    });
}

/// <summary>Khách hàng (doanh nghiệp / tổ chức)</summary>
public class Customer : IOwned, IBranchScoped
{
    public int Id { get; set; }

    /// <summary>Đơn vị (công ty / chi nhánh) – tự gán theo người phụ trách khi lưu</summary>
    [Display(Name = "Đơn vị")]
    public int BranchId { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập mã khách hàng"), StringLength(20)]
    [Display(Name = "Mã KH")]
    public string Code { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập tên khách hàng"), StringLength(200)]
    [Display(Name = "Tên khách hàng")]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "Phân loại")]
    public CustomerType Type { get; set; } = CustomerType.Prospect;

    [Display(Name = "Loại hình")]
    public CustomerKind Kind { get; set; } = CustomerKind.Business;

    // ---- Khách hàng cá nhân ----
    [Display(Name = "Giới tính")]
    public Gender? Gender { get; set; }

    [DataType(DataType.Date)]
    [Display(Name = "Ngày sinh")]
    public DateTime? BirthDate { get; set; }

    [StringLength(20)]
    [Display(Name = "Số CCCD / hộ chiếu")]
    public string? IdNumber { get; set; }

    [NotMapped] public bool IsIndividual => Kind == CustomerKind.Individual;

    [StringLength(100)]
    [Display(Name = "Ngành nghề")]
    public string? Industry { get; set; }

    [StringLength(20)]
    [Display(Name = "Mã số thuế")]
    public string? TaxCode { get; set; }

    [StringLength(20)]
    [Display(Name = "Điện thoại")]
    public string? Phone { get; set; }

    [EmailAddress(ErrorMessage = "Email không hợp lệ"), StringLength(150)]
    [Display(Name = "Email")]
    public string? Email { get; set; }

    [StringLength(200)]
    [Display(Name = "Website")]
    public string? Website { get; set; }

    [StringLength(300)]
    [Display(Name = "Địa chỉ")]
    public string? Address { get; set; }

    [StringLength(100)]
    [Display(Name = "Tỉnh / Thành phố")]
    public string? City { get; set; }

    [Range(0, 1_000_000)]
    [Display(Name = "Số nhân sự")]
    public int? EmployeeCount { get; set; }

    [Display(Name = "Phụ trách")]
    public int? OwnerId { get; set; }
    public AppUser? Owner { get; set; }

    [StringLength(2000)]
    [Display(Name = "Ghi chú")]
    public string? Description { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? UpdatedAt { get; set; }

    /// <summary>Bảng giá áp dụng khi lập báo giá cho khách hàng (trống = giá bán chuẩn)</summary>
    [Display(Name = "Bảng giá")]
    public int? PriceListId { get; set; }
    public PriceList? PriceList { get; set; }

    /// <summary>Điểm sức khoẻ 0–100 (tự tính mỗi giờ: tương tác, hỗ trợ, công nợ, NPS, hợp đồng); null = chưa tính / khách tiềm năng</summary>
    [Display(Name = "Sức khoẻ")]
    public int? HealthScore { get; set; }
    public DateTime? HealthUpdatedAt { get; set; }

    /// <summary>Điểm thưởng khách hàng thân thiết: số dư dùng được, tổng điểm tích lũy trọn đời (xét hạng) và hạng hiện tại (Id hạng trong cấu hình chương trình)</summary>
    [Display(Name = "Điểm thưởng")] public int LoyaltyPoints { get; set; }
    public int LoyaltyLifetime { get; set; }
    public DateTime? AnonymizedAt { get; set; }
    public int? LoyaltyTierId { get; set; }

    /// <summary>Phân khúc RFM (tự tính hằng giờ từ hoá đơn); điểm R-F-M dạng "545"</summary>
    [Display(Name = "Phân khúc RFM")] public RfmSegment? RfmSegment { get; set; }
    /// <summary>Hạn mức công nợ (đồng): tổng còn phải thu của hoá đơn đã phát hành + chứng từ mới không vượt quá; null = không giới hạn</summary>
    [Column(TypeName = "decimal(18,0)")][Range(0, 1_000_000_000_000)][Display(Name = "Hạn mức công nợ")] public decimal? CreditLimit { get; set; }
    /// <summary>Số ngày quá hạn tối đa của hoá đơn cũ trước khi chặn bán thêm; null = không xét</summary>
    [Range(0, 3650)][Display(Name = "Số ngày quá hạn tối đa")] public int? CreditDays { get; set; }
    /// <summary>Khách hàng đã giới thiệu khách này (chương trình giới thiệu; không ràng buộc khóa ngoại)</summary>
    [Display(Name = "Người giới thiệu")] public int? ReferredById { get; set; }
    /// <summary>Chu kỳ chăm sóc riêng của khách (ngày); null = theo quy tắc chung</summary>
    [Range(1, 365)][Display(Name = "Chu kỳ chăm sóc (ngày)")] public int? CareIntervalDays { get; set; }
    /// <summary>Hạn chăm sóc đã được giao việc (chặn giao trùng; cập nhật bởi tác vụ tự động)</summary>
    public DateTime? CareTaskDue { get; set; }
    /// <summary>Mã giới thiệu nhập trên form (mã khách hàng của người giới thiệu) – không lưu</summary>
    [NotMapped][StringLength(30)][Display(Name = "Mã giới thiệu")] public string? ReferrerCode { get; set; }
    [StringLength(3)] public string? RfmScore { get; set; }
    public DateTime? RfmUpdatedAt { get; set; }

    /// <summary>Chính sách SLA riêng của khách hàng (vd. khách VIP); trống = chính sách mặc định</summary>
    [Display(Name = "Chính sách SLA")]
    public int? SlaPolicyId { get; set; }
    public SlaPolicy? SlaPolicy { get; set; }

    public ICollection<Contact> Contacts { get; set; } = new List<Contact>();
}

/// <summary>Người liên hệ thuộc khách hàng</summary>
public class Contact : IOwned, IBranchScoped
{
    public int Id { get; set; }

    /// <summary>Đơn vị (công ty / chi nhánh) – tự gán theo người phụ trách khi lưu</summary>
    [Display(Name = "Đơn vị")]
    public int BranchId { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập họ tên"), StringLength(150)]
    [Display(Name = "Họ và tên")]
    public string FullName { get; set; } = string.Empty;

    [StringLength(100)]
    [Display(Name = "Chức vụ")]
    public string? JobTitle { get; set; }

    [Display(Name = "Khách hàng")]
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }

    [EmailAddress(ErrorMessage = "Email không hợp lệ"), StringLength(150)]
    [Display(Name = "Email")]
    public string? Email { get; set; }

    [StringLength(20)]
    [Display(Name = "Điện thoại")]
    public string? Phone { get; set; }

    [DataType(DataType.Date)]
    [Display(Name = "Ngày sinh")]
    public DateTime? BirthDate { get; set; }

    [Display(Name = "Liên hệ chính")]
    public bool IsPrimary { get; set; }

    [Display(Name = "Phụ trách")]
    public int? OwnerId { get; set; }
    public AppUser? Owner { get; set; }

    [StringLength(2000)]
    [Display(Name = "Ghi chú")]
    public string? Notes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    // ---- Cổng khách hàng ----
    /// <summary>Bản đồ quan hệ: báo cáo cho ai (cùng khách hàng), vai trò mua hàng, thái độ, độ thân thiết 1–5</summary>
    [Display(Name = "Báo cáo cho")] public int? ReportsToId { get; set; }
    public Contact? ReportsTo { get; set; }
    [Display(Name = "Vai trò mua hàng")] public BuyingRole? BuyingRole { get; set; }
    [Display(Name = "Thái độ")] public ContactAttitude? Attitude { get; set; }
    [Range(1, 5)][Display(Name = "Độ thân thiết")] public int? RelationshipStrength { get; set; }
    /// <summary>Đã xóa dữ liệu cá nhân theo yêu cầu / chính sách lưu trữ</summary>
    public DateTime? AnonymizedAt { get; set; }

    [Display(Name = "Được dùng cổng khách hàng")] public bool PortalEnabled { get; set; }
    [StringLength(500)] public string? PortalPasswordHash { get; set; }
    public DateTime? PortalLastLoginAt { get; set; }
}

/// <summary>Khách hàng tiềm năng chưa xác thực</summary>
public class Lead : IOwned, IBranchScoped
{
    public int Id { get; set; }

    /// <summary>Đơn vị (công ty / chi nhánh) – tự gán theo người phụ trách khi lưu</summary>
    [Display(Name = "Đơn vị")]
    public int BranchId { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập họ tên"), StringLength(150)]
    [Display(Name = "Họ và tên")]
    public string FullName { get; set; } = string.Empty;

    [StringLength(200)]
    [Display(Name = "Công ty")]
    public string? Company { get; set; }

    [StringLength(100)]
    [Display(Name = "Chức vụ")]
    public string? JobTitle { get; set; }

    [EmailAddress(ErrorMessage = "Email không hợp lệ"), StringLength(150)]
    [Display(Name = "Email")]
    public string? Email { get; set; }

    [StringLength(20)]
    [Display(Name = "Điện thoại")]
    public string? Phone { get; set; }

    [Display(Name = "Nguồn")]
    public LeadSource Source { get; set; } = LeadSource.Website;
    /// <summary>Khách hàng đã giới thiệu lead này (chuyển đổi lead thì chuyển sang khách hàng mới)</summary>
    public int? ReferredById { get; set; }
    [NotMapped][StringLength(30)][Display(Name = "Mã giới thiệu")] public string? ReferrerCode { get; set; }

    [Display(Name = "Trạng thái")]
    public LeadStatus Status { get; set; } = LeadStatus.New;

    [Display(Name = "Mức độ")]
    public LeadRating Rating { get; set; } = LeadRating.Warm;

    [Column(TypeName = "decimal(18,0)")]
    [Range(0, 1_000_000_000_000)]
    [Display(Name = "Giá trị dự kiến")]
    public decimal EstimatedValue { get; set; }

    [Display(Name = "Phụ trách")]
    public int? OwnerId { get; set; }
    public AppUser? Owner { get; set; }

    [StringLength(2000)]
    [Display(Name = "Nhu cầu / ghi chú")]
    public string? Description { get; set; }

    [Display(Name = "Chiến dịch")]
    public int? CampaignId { get; set; }
    public Campaign? Campaign { get; set; }

    public int? ConvertedCustomerId { get; set; }
    public Customer? ConvertedCustomer { get; set; }
    public int? ConvertedOpportunityId { get; set; }
    public DateTime? ConvertedAt { get; set; }

    /// <summary>Điểm lead 0–100 (tự tính: mức độ, nguồn, thông tin, giá trị, tương tác) – để ưu tiên chăm sóc</summary>
    [Display(Name = "Điểm lead")]
    public int Score { get; set; }

    // ---- Lead từ form website: form gửi, nguồn quảng cáo (UTM), trang gửi ----
    [Display(Name = "Form website")] public int? WebFormId { get; set; }
    public WebForm? WebForm { get; set; }
    [StringLength(100)][Display(Name = "UTM source")] public string? UtmSource { get; set; }
    [StringLength(100)][Display(Name = "UTM medium")] public string? UtmMedium { get; set; }
    [StringLength(150)][Display(Name = "UTM campaign")] public string? UtmCampaign { get; set; }
    [StringLength(500)][Display(Name = "Trang gửi form")] public string? LandingPage { get; set; }
    [StringLength(500)][Display(Name = "Trang giới thiệu")] public string? Referrer { get; set; }
    /// <summary>Thời điểm người gửi đồng ý xử lý dữ liệu cá nhân (form website)</summary>
    [Display(Name = "Đồng ý xử lý dữ liệu")] public DateTime? ConsentAt { get; set; }
    public DateTime? AnonymizedAt { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>Cơ hội bán hàng</summary>
public class Opportunity : IOwned, IBranchScoped
{
    public int Id { get; set; }

    /// <summary>Đơn vị (công ty / chi nhánh) – tự gán theo người phụ trách khi lưu</summary>
    [Display(Name = "Đơn vị")]
    public int BranchId { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập tên cơ hội"), StringLength(200)]
    [Display(Name = "Tên cơ hội")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng chọn khách hàng")]
    [Display(Name = "Khách hàng")]
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }

    [Display(Name = "Người liên hệ")]
    public int? ContactId { get; set; }
    public Contact? Contact { get; set; }

    [Display(Name = "Giai đoạn")]
    public OpportunityStage Stage { get; set; } = OpportunityStage.Prospecting;

    [Column(TypeName = "decimal(18,0)")]
    [Range(0, 1_000_000_000_000, ErrorMessage = "Giá trị không hợp lệ")]
    [Display(Name = "Giá trị")]
    public decimal Amount { get; set; }

    [Range(0, 100)]
    [Display(Name = "Xác suất (%)")]
    public int Probability { get; set; } = 10;

    [DataType(DataType.Date)]
    [Display(Name = "Dự kiến chốt")]
    public DateTime? ExpectedCloseDate { get; set; }

    /// <summary>Nhóm dự báo do người phụ trách đánh giá (null = tự xếp theo xác suất)</summary>
    [Display(Name = "Nhóm dự báo")]
    public ForecastCategory? ForecastCategory { get; set; }

    [Display(Name = "Nguồn")]
    public LeadSource? Source { get; set; }

    [Display(Name = "Chiến dịch")]
    public int? CampaignId { get; set; }
    public Campaign? Campaign { get; set; }

    [Display(Name = "Phụ trách")]
    public int? OwnerId { get; set; }
    public AppUser? Owner { get; set; }

    [StringLength(500)]
    [Display(Name = "Lý do thua")]
    public string? LostReason { get; set; }

    [StringLength(2000)]
    [Display(Name = "Mô tả")]
    public string? Description { get; set; }

    [Display(Name = "Ngày chốt")]
    public DateTime? ClosedAt { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    [NotMapped] public bool IsClosed => Stage is OpportunityStage.ClosedWon or OpportunityStage.ClosedLost;
    [NotMapped] public decimal WeightedAmount => Amount * Probability / 100m;
}

/// <summary>Hoạt động chăm sóc: cuộc gọi, cuộc họp, email, công việc</summary>
public class Activity : IOwned, IBranchScoped
{
    public int Id { get; set; }

    /// <summary>Đơn vị (công ty / chi nhánh) – tự gán theo người phụ trách khi lưu</summary>
    [Display(Name = "Đơn vị")]
    public int BranchId { get; set; }

    [Display(Name = "Loại")]
    public ActivityType Type { get; set; } = ActivityType.Call;

    [Required(ErrorMessage = "Vui lòng nhập tiêu đề"), StringLength(200)]
    [Display(Name = "Tiêu đề")]
    public string Subject { get; set; } = string.Empty;

    [Display(Name = "Thời hạn")]
    public DateTime DueDate { get; set; } = DateTime.Today.AddHours(9);

    [Display(Name = "Trạng thái")]
    public ActivityStatus Status { get; set; } = ActivityStatus.Planned;

    [Display(Name = "Ưu tiên")]
    public Priority Priority { get; set; } = Priority.Normal;

    [Display(Name = "Phụ trách")]
    public int? OwnerId { get; set; }
    public AppUser? Owner { get; set; }

    [Display(Name = "Khách hàng")] public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    [Display(Name = "Người liên hệ")] public int? ContactId { get; set; }
    public Contact? Contact { get; set; }
    [Display(Name = "Lead")] public int? LeadId { get; set; }
    public Lead? Lead { get; set; }
    [Display(Name = "Cơ hội")] public int? OpportunityId { get; set; }
    public Opportunity? Opportunity { get; set; }
    [Display(Name = "Phiếu hỗ trợ")] public int? TicketId { get; set; }
    public Ticket? Ticket { get; set; }
    /// <summary>Việc chính của phiếu hỗ trợ (tự tạo / chuyển / hoàn thành theo người xử lý và trạng thái phiếu)</summary>
    public bool IsTicketMain { get; set; }

    // ---- Quản lý công việc ----
    [Display(Name = "Người giao việc")]
    public int? AssignedById { get; set; }
    public AppUser? AssignedBy { get; set; }
    [Display(Name = "Bắt đầu làm")]
    public DateTime? StartedAt { get; set; }
    [Range(0, 100)]
    [Display(Name = "Tiến độ (%)")]
    public int Progress { get; set; }
    public ICollection<TaskChecklistItem> Checklist { get; set; } = new List<TaskChecklistItem>();
    public ICollection<TaskComment> Comments { get; set; } = new List<TaskComment>();

    /// <summary>Trạng thái trên bảng công việc: todo / doing / done / cancelled</summary>
    [NotMapped] public string Board => Status == ActivityStatus.Completed ? "done" : Status == ActivityStatus.Cancelled ? "cancelled" : StartedAt.HasValue ? "doing" : "todo";

    [StringLength(2000)]
    [Display(Name = "Nội dung / kết quả")]
    public string? Description { get; set; }

    public DateTime? CompletedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    [NotMapped] public bool IsOverdue => Status == ActivityStatus.Planned && DueDate < DateTime.Now;
}

/// <summary>Sản phẩm / dịch vụ</summary>
public class Product
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập mã"), StringLength(30)]
    [Display(Name = "Mã sản phẩm")]
    public string Code { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập tên"), StringLength(200)]
    [Display(Name = "Tên sản phẩm / dịch vụ")]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "Loại")]
    public ProductType Type { get; set; } = ProductType.Goods;

    [StringLength(100)]
    [Display(Name = "Nhóm")]
    public string? Category { get; set; }

    [Required, StringLength(30)]
    [Display(Name = "Đơn vị tính")]
    public string Unit { get; set; } = "Gói";

    [Column(TypeName = "decimal(18,0)")]
    [Range(0, 100_000_000_000)]
    [Display(Name = "Giá bán")]
    public decimal UnitPrice { get; set; }

    [Column(TypeName = "decimal(18,0)")]
    [Range(0, 100_000_000_000)]
    [Display(Name = "Giá vốn")]
    public decimal CostPrice { get; set; }

    [Column(TypeName = "decimal(5,2)")]
    [Range(0, 100)]
    [Display(Name = "Thuế GTGT (%)")]
    public decimal VatPercent { get; set; } = 10;

    [StringLength(100)]
    [Display(Name = "Hãng sản xuất")]
    public string? Brand { get; set; }

    [StringLength(100)]
    [Display(Name = "Xuất xứ")]
    public string? Origin { get; set; }


    /// <summary>Chu kỳ bảo trì định kỳ (tháng)</summary>
    [Range(1, 120)][Display(Name = "Bảo trì mỗi (tháng)")]
    public int? MaintenanceMonths { get; set; }

    [Range(0, 600)]
    [Display(Name = "Bảo hành (tháng)")]
    public int? WarrantyMonths { get; set; }

    /// <summary>Tồn tối thiểu: tồn khả dụng dưới mức này thì cảnh báo cần nhập thêm</summary>
    [Column(TypeName = "decimal(18,2)")]
    [Range(0, 1_000_000)]
    [Display(Name = "Tồn tối thiểu")]
    public decimal? MinStock { get; set; }

    [StringLength(1000)]
    [Display(Name = "Quy cách / thông số")]
    public string? Specification { get; set; }

    /// <summary>Biên lãi gộp trên giá bán (%)</summary>
    [NotMapped] public decimal GrossMargin => UnitPrice == 0 || CostPrice == 0 ? 0 : Math.Round((UnitPrice - CostPrice) * 100m / UnitPrice, 1);

    [Display(Name = "Đang kinh doanh")]
    public bool IsActive { get; set; } = true;

    [StringLength(1000)]
    [Display(Name = "Mô tả")]
    public string? Description { get; set; }
}

/// <summary>Báo giá</summary>
public class Quote : IOwned, IBranchScoped
{
    public int Id { get; set; }

    /// <summary>Đơn vị (công ty / chi nhánh) – tự gán theo người phụ trách khi lưu</summary>
    [Display(Name = "Đơn vị")]
    public int BranchId { get; set; }

    [Required, StringLength(30)]
    [Display(Name = "Số báo giá")]
    public string Number { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng chọn khách hàng")]
    [Display(Name = "Khách hàng")]
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }

    [Display(Name = "Người nhận")]
    public int? ContactId { get; set; }
    public Contact? Contact { get; set; }

    [Display(Name = "Cơ hội")]
    public int? OpportunityId { get; set; }
    public Opportunity? Opportunity { get; set; }

    [DataType(DataType.Date)]
    [Display(Name = "Ngày báo giá")]
    public DateTime QuoteDate { get; set; } = DateTime.Today;

    [DataType(DataType.Date)]
    [Display(Name = "Hiệu lực đến")]
    public DateTime ValidUntil { get; set; } = DateTime.Today.AddDays(30);

    [Display(Name = "Trạng thái")]
    public QuoteStatus Status { get; set; } = QuoteStatus.Draft;

    [Column(TypeName = "decimal(5,2)")]
    [Range(0, 100)]
    [Display(Name = "Chiết khấu chung (%)")]
    public decimal DiscountPercent { get; set; }

    [Column(TypeName = "decimal(5,2)")]
    [Range(0, 100)]
    [Display(Name = "Thuế GTGT (%)")]
    public decimal VatPercent { get; set; } = 10;

    [Column(TypeName = "decimal(18,0)")][Display(Name = "Cộng tiền hàng")] public decimal SubTotal { get; set; }
    [Column(TypeName = "decimal(18,0)")][Display(Name = "Chiết khấu")] public decimal DiscountAmount { get; set; }
    /// <summary>Voucher khuyến mãi áp vào báo giá: giảm trên tiền hàng sau chiết khấu, trước thuế; không tính vào chiết khấu cần duyệt</summary>
    [StringLength(30)][Display(Name = "Mã voucher")] public string? VoucherCode { get; set; }
    [Column(TypeName = "decimal(18,0)")][Display(Name = "Giảm theo voucher")] public decimal VoucherDiscount { get; set; }
    [Column(TypeName = "decimal(18,0)")][Display(Name = "Thuế GTGT")] public decimal VatAmount { get; set; }
    [Column(TypeName = "decimal(18,0)")][Display(Name = "Tổng thanh toán")] public decimal Total { get; set; }

    [Display(Name = "Phụ trách")]
    public int? OwnerId { get; set; }
    public AppUser? Owner { get; set; }

    [StringLength(2000)]
    [Display(Name = "Điều khoản / ghi chú")]
    public string? Terms { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    // ---- Duyệt chiết khấu vượt hạn mức ----
    [Display(Name = "Duyệt chiết khấu")]
    public QuoteApproval ApprovalStatus { get; set; } = QuoteApproval.None;
    /// <summary>Tỷ lệ chiết khấu thực tế so với giá bán (%) – tính khi lưu</summary>
    [Column(TypeName = "decimal(5,2)")]
    [Display(Name = "Chiết khấu thực tế (%)")]
    public decimal EffectiveDiscount { get; set; }
    public int? DiscountApprovedById { get; set; }
    public AppUser? DiscountApprovedBy { get; set; }
    public DateTime? DiscountApprovedAt { get; set; }
    [StringLength(500)] public string? ApprovalNote { get; set; }

    public ICollection<QuoteLine> Lines { get; set; } = new List<QuoteLine>();

    /// <summary>Tính lại tổng tiền từ các dòng</summary>
    public void Recalculate()
    {
        foreach (var l in Lines) l.Recalculate();
        SubTotal = Lines.Sum(l => l.LineTotal);
        DiscountAmount = Math.Round(SubTotal * DiscountPercent / 100m, 0);
        VoucherDiscount = Math.Clamp(VoucherDiscount, 0, Math.Max(0, SubTotal - DiscountAmount));
        VatAmount = Math.Round((SubTotal - DiscountAmount - VoucherDiscount) * VatPercent / 100m, 0);
        Total = SubTotal - DiscountAmount - VoucherDiscount + VatAmount;
    }
}

public class QuoteLine
{
    public int Id { get; set; }
    public int QuoteId { get; set; }
    public Quote? Quote { get; set; }

    public int? ProductId { get; set; }
    public Product? Product { get; set; }

    [Required, StringLength(300)]
    public string Description { get; set; } = string.Empty;

    [StringLength(30)]
    public string? Unit { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal Quantity { get; set; } = 1;

    [Column(TypeName = "decimal(18,0)")]
    public decimal UnitPrice { get; set; }

    [Column(TypeName = "decimal(5,2)")]
    public decimal DiscountPercent { get; set; }

    [Column(TypeName = "decimal(18,0)")]
    public decimal LineTotal { get; set; }

    public int SortOrder { get; set; }

    public void Recalculate() =>
        LineTotal = Math.Round(Quantity * UnitPrice * (1 - DiscountPercent / 100m), 0);
}

/// <summary>
/// Mục danh mục dùng chung (ngành nghề, tỉnh/thành, nhóm sản phẩm, đơn vị tính, lý do thua).
/// Bản ghi nghiệp vụ lưu theo tên tiếng Việt (Name); NameEn dùng để hiển thị khi giao diện tiếng Anh.
/// </summary>
public class CatalogItem
{
    public int Id { get; set; }

    [Display(Name = "Nhóm danh mục")]
    public CatalogGroup Group { get; set; }

    /// <summary>Mã ngắn, duy nhất trong nhóm (VD: HN, TPHCM). Để trống khi nhập → tự sinh từ tên.</summary>
    [StringLength(30)]
    [RegularExpression(@"^[A-Za-z0-9_.\-]+$", ErrorMessage = "Mã chỉ gồm chữ không dấu, số, dấu chấm, gạch ngang, gạch dưới")]
    [Display(Name = "Mã")]
    public string? Code { get; set; }   // DB: NOT NULL (cấu hình trong CrmDbContext); form để trống → tự sinh

    [Required(ErrorMessage = "Vui lòng nhập tên"), StringLength(200)]
    [Display(Name = "Tên (tiếng Việt)")]
    public string Name { get; set; } = string.Empty;

    [StringLength(200)]
    [Display(Name = "Tên (tiếng Anh)")]
    public string? NameEn { get; set; }

    [Range(0, 9999)]
    [Display(Name = "Thứ tự")]
    public int SortOrder { get; set; }

    [Display(Name = "Đang sử dụng")]
    public bool IsActive { get; set; } = true;

    [NotMapped] public string DisplayName => CRM.Web.Infrastructure.I18n.IsEnglish && !string.IsNullOrWhiteSpace(NameEn) ? NameEn! : Name;
}

/// <summary>
/// Phương án kinh doanh (PAKD) của một thương vụ: giá vốn – giá bán – chi phí – lợi nhuận,
/// được quản lý duyệt trước khi ký hợp đồng. Số tiền tính trước thuế GTGT.
/// </summary>
public class BusinessPlan : IOwned, IBranchScoped
{
    /// <summary>Đơn vị (công ty / chi nhánh) – tự gán theo người phụ trách khi lưu</summary>
    [Display(Name = "Đơn vị")]
    public int BranchId { get; set; }

    /// <summary>Ngưỡng cảnh báo tỷ suất lợi nhuận (%)</summary>
    public const decimal LowMargin = 10m, GoodMargin = 20m;

    public int Id { get; set; }

    [Required, StringLength(30)]
    [Display(Name = "Số PAKD")]
    public string Number { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập tên phương án"), StringLength(200)]
    [Display(Name = "Tên phương án")]
    public string Title { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng chọn khách hàng")]
    [Display(Name = "Khách hàng")]
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }

    [Display(Name = "Cơ hội")]
    public int? OpportunityId { get; set; }
    public Opportunity? Opportunity { get; set; }

    [Display(Name = "Báo giá")]
    public int? QuoteId { get; set; }
    public Quote? Quote { get; set; }

    [DataType(DataType.Date)]
    [Display(Name = "Ngày lập")]
    public DateTime PlanDate { get; set; } = DateTime.Today;

    [Display(Name = "Trạng thái")]
    public BusinessPlanStatus Status { get; set; } = BusinessPlanStatus.Draft;

    [Column(TypeName = "decimal(18,0)")][Display(Name = "Doanh thu")] public decimal Revenue { get; set; }
    [Column(TypeName = "decimal(18,0)")][Display(Name = "Giá vốn")] public decimal CostOfGoods { get; set; }
    [Column(TypeName = "decimal(18,0)")][Display(Name = "Chi phí khác")] public decimal OtherCosts { get; set; }
    [Column(TypeName = "decimal(18,0)")][Display(Name = "Lợi nhuận")] public decimal Profit { get; set; }
    [Column(TypeName = "decimal(9,2)")][Display(Name = "Tỷ suất lợi nhuận (%)")] public decimal MarginPercent { get; set; }

    [StringLength(2000)]
    [Display(Name = "Thuyết minh / ghi chú")]
    public string? Notes { get; set; }

    [Display(Name = "Phụ trách")]
    public int? OwnerId { get; set; }
    public AppUser? Owner { get; set; }

    public DateTime? SubmittedAt { get; set; }

    [Display(Name = "Người duyệt")]
    public int? ApprovedById { get; set; }
    public AppUser? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }

    [StringLength(1000)]
    [Display(Name = "Ý kiến duyệt")]
    public string? ApprovalNote { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? UpdatedAt { get; set; }

    public ICollection<BusinessPlanLine> Lines { get; set; } = new List<BusinessPlanLine>();
    public ICollection<BusinessPlanCost> Costs { get; set; } = new List<BusinessPlanCost>();

    [NotMapped] public decimal GrossProfit => Revenue - CostOfGoods;
    [NotMapped] public bool IsEditable => Status is BusinessPlanStatus.Draft or BusinessPlanStatus.Rejected;

    public void Recalculate()
    {
        foreach (var l in Lines) l.Recalculate();
        Revenue = Lines.Sum(l => l.SaleTotal);
        CostOfGoods = Lines.Sum(l => l.CostTotal);
        OtherCosts = Costs.Sum(c => c.Amount);
        Profit = Revenue - CostOfGoods - OtherCosts;
        MarginPercent = Revenue == 0 ? 0 : Math.Round(Profit * 100m / Revenue, 2);
    }

    /// <summary>Lớp màu theo tỷ suất: thấp (đỏ) / trung bình (vàng) / tốt (xanh)</summary>
    public static string MarginCss(decimal margin) =>
        margin < LowMargin ? "bg-danger" : margin < GoodMargin ? "bg-warning text-dark" : "bg-success";
}

/// <summary>Dòng hàng hóa / dịch vụ của PAKD</summary>
public class BusinessPlanLine
{
    public int Id { get; set; }
    public int BusinessPlanId { get; set; }
    public BusinessPlan? BusinessPlan { get; set; }

    public int? ProductId { get; set; }
    public Product? Product { get; set; }

    [Required, StringLength(300)]
    public string Description { get; set; } = string.Empty;

    [StringLength(30)]
    public string? Unit { get; set; }

    [Column(TypeName = "decimal(18,2)")] public decimal Quantity { get; set; } = 1;
    [Column(TypeName = "decimal(18,0)")] public decimal CostPrice { get; set; }
    [Column(TypeName = "decimal(18,0)")] public decimal SalePrice { get; set; }
    [Column(TypeName = "decimal(18,0)")] public decimal CostTotal { get; set; }
    [Column(TypeName = "decimal(18,0)")] public decimal SaleTotal { get; set; }

    public int SortOrder { get; set; }

    [NotMapped] public decimal GrossProfit => SaleTotal - CostTotal;
    [NotMapped] public decimal GrossMargin => SaleTotal == 0 ? 0 : Math.Round(GrossProfit * 100m / SaleTotal, 1);

    public void Recalculate()
    {
        CostTotal = Math.Round(Quantity * CostPrice, 0);
        SaleTotal = Math.Round(Quantity * SalePrice, 0);
    }
}

/// <summary>Khoản chi phí khác của PAKD (vận chuyển, lắp đặt, hoa hồng...) – loại chi phí lấy từ danh mục</summary>
public class BusinessPlanCost
{
    public int Id { get; set; }
    public int BusinessPlanId { get; set; }
    public BusinessPlan? BusinessPlan { get; set; }

    [Required, StringLength(200)]
    public string Category { get; set; } = string.Empty;

    [StringLength(300)]
    public string? Description { get; set; }

    [Column(TypeName = "decimal(18,0)")] public decimal Amount { get; set; }

    public int SortOrder { get; set; }
}

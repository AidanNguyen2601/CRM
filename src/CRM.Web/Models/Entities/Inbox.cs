using System.ComponentModel.DataAnnotations;

namespace CRM.Web.Models.Entities;

// ================== Hộp thư hợp nhất & định danh xuyên kênh ==================

/// <summary>Kênh trao đổi với khách hàng. Email / chat website đã kết nối; Zalo, Facebook, SMS, điện thoại dành cho tích hợp sau.</summary>
public enum ChannelType
{
    [Display(Name = "Email")] Email = 1,
    [Display(Name = "Chat website")] WebChat = 2,
    [Display(Name = "Zalo")] Zalo = 3,
    [Display(Name = "Facebook Messenger")] Facebook = 4,
    [Display(Name = "SMS")] Sms = 5,
    [Display(Name = "Điện thoại")] Phone = 6
}

public enum ConversationStatus
{
    [Display(Name = "Mới")] New = 1,
    [Display(Name = "Đang xử lý")] Open = 2,
    [Display(Name = "Chờ khách phản hồi")] Pending = 3,
    [Display(Name = "Đã đóng")] Closed = 4
}

public enum MessageDirection
{
    [Display(Name = "Khách gửi")] Inbound = 1,
    [Display(Name = "Nhân viên trả lời")] Outbound = 2,
    [Display(Name = "Ghi chú nội bộ")] Note = 3,
    [Display(Name = "Hệ thống")] System = 4
}

/// <summary>
/// Một danh tính của người liên lạc trên một kênh (địa chỉ email, mã khách chat website, Zalo ID...).
/// Gắn với người liên hệ / khách hàng / lead để mọi kênh của cùng một người gom về một hồ sơ.
/// </summary>
public class ChannelIdentity
{
    public int Id { get; set; }
    public ChannelType Channel { get; set; }
    /// <summary>Định danh đã chuẩn hoá trên kênh: email chữ thường, số điện thoại, mã băm của khách chat website...</summary>
    [Required, StringLength(200)] public string ExternalId { get; set; } = string.Empty;
    [StringLength(150)][Display(Name = "Tên hiển thị")] public string? DisplayName { get; set; }
    [StringLength(150)] public string? Email { get; set; }
    [StringLength(30)] public string? Phone { get; set; }
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public int? ContactId { get; set; }
    public Contact? Contact { get; set; }
    public int? LeadId { get; set; }
    public Lead? Lead { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime LastSeenAt { get; set; } = DateTime.Now;
}

/// <summary>Cuộc trò chuyện với khách trên một kênh (luồng email, phiên chat website...)</summary>
public class Conversation
{
    public int Id { get; set; }
    /// <summary>Mã cuộc trò chuyện HT-yyyy-0001; ghi trong tiêu đề email để thư trả lời ghép đúng luồng</summary>
    [Required, StringLength(20)] public string Number { get; set; } = string.Empty;
    public ChannelType Channel { get; set; }
    public int IdentityId { get; set; }
    public ChannelIdentity? Identity { get; set; }
    [StringLength(200)][Display(Name = "Chủ đề")] public string? Subject { get; set; }
    public ConversationStatus Status { get; set; } = ConversationStatus.New;
    [Display(Name = "Người xử lý")] public int? AssignedToId { get; set; }
    public AppUser? AssignedTo { get; set; }
    // Sao chép từ danh tính khi tạo / khi gắn – dùng để lọc, phân quyền và hiện trên khách hàng 360°
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public int? ContactId { get; set; }
    public Contact? Contact { get; set; }
    public int? LeadId { get; set; }
    public Lead? Lead { get; set; }
    /// <summary>Phiếu hỗ trợ tạo từ cuộc trò chuyện</summary>
    public int? TicketId { get; set; }
    public Ticket? Ticket { get; set; }
    /// <summary>Có tin nhắn mới của khách mà nhân viên chưa xem</summary>
    public bool HasUnread { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime LastMessageAt { get; set; } = DateTime.Now;
    public DateTime? LastInboundAt { get; set; }
    /// <summary>Hạn phản hồi đầu tiên (cấu hình trong Hộp thư → Cài đặt)</summary>
    public DateTime? FirstResponseDueAt { get; set; }
    public DateTime? FirstRespondedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public ICollection<ConversationMessage> Messages { get; set; } = new List<ConversationMessage>();

    public bool IsOpen => Status != ConversationStatus.Closed;
    public bool ResponseOverdue(DateTime now) => FirstRespondedAt == null && FirstResponseDueAt < now && IsOpen;
}

public class ConversationMessage
{
    public int Id { get; set; }
    public int ConversationId { get; set; }
    public Conversation? Conversation { get; set; }
    public MessageDirection Direction { get; set; }
    [Required, StringLength(4000)] public string Body { get; set; } = string.Empty;
    /// <summary>Nhân viên viết (trả lời / ghi chú); null với tin của khách</summary>
    public int? AuthorId { get; set; }
    public AppUser? Author { get; set; }
    /// <summary>Tên người gửi phía khách</summary>
    [StringLength(150)] public string? AuthorName { get; set; }
    /// <summary>Email đã xếp hàng gửi cho tin trả lời qua kênh email</summary>
    public int? EmailMessageId { get; set; }
    /// <summary>Mã tin trên kênh ngoài (Message-ID email...) – chống nhận trùng</summary>
    [StringLength(300)] public string? ExternalId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

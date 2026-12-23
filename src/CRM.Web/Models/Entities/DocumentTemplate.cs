using System.ComponentModel.DataAnnotations;

namespace CRM.Web.Models.Entities;

/// <summary>Mẫu chứng từ Word (.docx) có trường trộn {{Bien}} – dùng xuất Word / PDF cho báo giá, hợp đồng, hoá đơn, phiếu thu...</summary>
public class DocumentTemplate
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Vui lòng nhập tên mẫu"), StringLength(150)]
    [Display(Name = "Tên mẫu")] public string Name { get; set; } = string.Empty;
    /// <summary>Quote / Contract / Invoice / Payment / Customer / Opportunity / Ticket</summary>
    [Required, StringLength(30)]
    [Display(Name = "Loại chứng từ")] public string DocType { get; set; } = "Quote";
    [StringLength(500)][Display(Name = "Mô tả")] public string? Description { get; set; }
    [Required, StringLength(200)] public string FileName { get; set; } = string.Empty;
    public byte[] Content { get; set; } = Array.Empty<byte>();
    public int Size { get; set; }
    /// <summary>Mẫu mặc định của loại chứng từ (hiện đầu danh sách)</summary>
    [Display(Name = "Mặc định")] public bool IsDefault { get; set; }
    [Display(Name = "Đang dùng")] public bool IsActive { get; set; } = true;
    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? UpdatedAt { get; set; }
}

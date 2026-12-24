using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace CRM.Web.Models.Entities;

/// <summary>Phần thưởng giới thiệu: khách được giới thiệu có phiếu thu đầu tiên → người giới thiệu nhận điểm / voucher (mỗi khách được giới thiệu một lần)</summary>
public class ReferralReward
{
    public int Id { get; set; }
    public int ReferrerId { get; set; }
    public int ReferredId { get; set; }
    /// <summary>Phiếu thu kích hoạt thưởng (không ràng buộc khóa ngoại)</summary>
    public int? PaymentId { get; set; }
    [Column(TypeName = "decimal(18,0)")] public decimal PaidAmount { get; set; }
    public int Points { get; set; }
    public int? VoucherId { get; set; }
    [StringLength(300)] public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

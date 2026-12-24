using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace CRM.Web.Models.Entities;

/// <summary>Đối thủ cạnh tranh (danh mục dùng chung)</summary>
public class Competitor
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập tên đối thủ"), StringLength(200)]
    [Display(Name = "Tên đối thủ")]
    public string Name { get; set; } = string.Empty;

    [StringLength(200)][Display(Name = "Website")] public string? Website { get; set; }

    [StringLength(1000)][Display(Name = "Sản phẩm / phân khúc")] public string? Products { get; set; }

    [StringLength(1000)][Display(Name = "Điểm mạnh")] public string? Strengths { get; set; }

    [StringLength(1000)][Display(Name = "Điểm yếu")] public string? Weaknesses { get; set; }

    [StringLength(1000)][Display(Name = "Cách đối phó")] public string? Tactics { get; set; }

    [Display(Name = "Đang theo dõi")] public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>Đối thủ tham gia một cơ hội: giá chào của đối thủ, ghi chú; IsWinner = đối thủ thắng khi mình thua</summary>
public class OpportunityCompetitor
{
    public int Id { get; set; }

    public int OpportunityId { get; set; }
    public Opportunity? Opportunity { get; set; }

    public int CompetitorId { get; set; }
    public Competitor? Competitor { get; set; }

    [Column(TypeName = "decimal(18,0)")]
    [Range(0, 1_000_000_000_000)]
    [Display(Name = "Giá chào của đối thủ")]
    public decimal? Price { get; set; }

    [StringLength(500)][Display(Name = "Ghi chú")] public string? Notes { get; set; }

    [Display(Name = "Đối thủ thắng")] public bool IsWinner { get; set; }

    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

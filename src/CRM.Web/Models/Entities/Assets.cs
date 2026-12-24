using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace CRM.Web.Models.Entities;

public enum AssetVisitKind
{
    [Display(Name = "Bảo trì định kỳ")] Maintenance = 1,
    [Display(Name = "Sửa chữa")] Repair = 2,
    [Display(Name = "Bảo hành")] Warranty = 3,
    [Display(Name = "Kiểm tra")] Inspection = 4
}

/// <summary>
/// Thiết bị / hàng hoá đã bán cho khách (theo dõi bảo hành và bảo trì định kỳ). Tự tạo khi phát hành hoá đơn có sản phẩm đặt thời hạn
/// bảo hành / chu kỳ bảo trì, hoặc thêm tay.
/// </summary>
public class CustomerAsset
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Vui lòng chọn khách hàng")][Display(Name = "Khách hàng")] public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    [Display(Name = "Sản phẩm")] public int? ProductId { get; set; }
    public Product? Product { get; set; }
    [Required(ErrorMessage = "Vui lòng nhập tên thiết bị"), StringLength(200)][Display(Name = "Tên thiết bị / hàng hoá")] public string Name { get; set; } = string.Empty;
    [StringLength(200)][Display(Name = "Số serial")] public string? SerialNumber { get; set; }
    [Column(TypeName = "decimal(18,2)")][Range(0.01, 1_000_000)][Display(Name = "Số lượng")] public decimal Quantity { get; set; } = 1;
    [StringLength(200)][Display(Name = "Vị trí lắp đặt")] public string? Location { get; set; }
    /// <summary>Hoá đơn / hợp đồng bán ra (không ràng buộc khóa ngoại)</summary>
    public int? InvoiceId { get; set; }
    public int? ContractId { get; set; }
    [DataType(DataType.Date)][Display(Name = "Ngày bàn giao")] public DateTime InstalledAt { get; set; } = DateTime.Today;
    [DataType(DataType.Date)][Display(Name = "Hết hạn bảo hành")] public DateTime? WarrantyEnd { get; set; }
    [Range(1, 120)][Display(Name = "Bảo trì mỗi (tháng)")] public int? MaintenanceMonths { get; set; }
    [DataType(DataType.Date)][Display(Name = "Bảo trì kế tiếp")] public DateTime? NextMaintenanceDate { get; set; }
    [DataType(DataType.Date)][Display(Name = "Bảo trì gần nhất")] public DateTime? LastMaintenanceDate { get; set; }
    /// <summary>Đã giao việc bảo trì cho ngày bảo trì này (chặn giao trùng)</summary>
    public DateTime? MaintenanceTaskFor { get; set; }
    /// <summary>Đã báo sắp hết bảo hành</summary>
    public DateTime? WarrantyNotifiedAt { get; set; }
    /// <summary>Hợp đồng dịch vụ / bảo trì đang bao thiết bị (SLA, số lần bảo trì theo hợp đồng); không ràng buộc khóa ngoại</summary>
    [Display(Name = "Hợp đồng dịch vụ")] public int? ServiceContractId { get; set; }
    [Display(Name = "Ngừng theo dõi")] public bool IsRetired { get; set; }
    [StringLength(500)][Display(Name = "Ghi chú")] public string? Notes { get; set; }
    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    [NotMapped] public bool UnderWarranty => WarrantyEnd.HasValue && WarrantyEnd.Value.Date >= DateTime.Today;
}

/// <summary>Một lần bảo trì / sửa chữa / bảo hành thiết bị</summary>
public class AssetVisit
{
    public int Id { get; set; }
    public int AssetId { get; set; }
    public CustomerAsset? Asset { get; set; }
    [DataType(DataType.Date)][Display(Name = "Ngày thực hiện")] public DateTime VisitDate { get; set; } = DateTime.Today;
    [Display(Name = "Loại")] public AssetVisitKind Kind { get; set; } = AssetVisitKind.Maintenance;
    [StringLength(1000)][Display(Name = "Nội dung / kết quả")] public string? Notes { get; set; }
    [Column(TypeName = "decimal(18,0)")][Range(0, 100_000_000_000)][Display(Name = "Chi phí")] public decimal Cost { get; set; }
    public int? TicketId { get; set; }
    /// <summary>Thực hiện theo hợp đồng dịch vụ (tính vào số lần bảo trì của hợp đồng)</summary>
    public int? ContractId { get; set; }
    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

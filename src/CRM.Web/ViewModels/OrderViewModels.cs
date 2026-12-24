using System.ComponentModel.DataAnnotations;

namespace CRM.Web.ViewModels;

public class SalesOrderFormViewModel
{
    public int Id { get; set; }

    [Display(Name = "Số đơn hàng")]
    public string Number { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng chọn khách hàng")]
    [Display(Name = "Khách hàng")]
    public int? CustomerId { get; set; }

    public int? QuoteId { get; set; }
    public int? ContractId { get; set; }
    public int? OpportunityId { get; set; }
    public string? SourceText { get; set; }

    [DataType(DataType.Date)][Display(Name = "Ngày đặt hàng")] public DateTime OrderDate { get; set; } = DateTime.Today;
    [DataType(DataType.Date)][Display(Name = "Ngày giao yêu cầu")] public DateTime? RequestedDate { get; set; }

    [Display(Name = "Kho xuất")] public int? WarehouseId { get; set; }

    [StringLength(500)][Display(Name = "Địa chỉ giao hàng")] public string? ShippingAddress { get; set; }
    [StringLength(100)][Display(Name = "Người nhận")] public string? ReceiverName { get; set; }
    [StringLength(30)][Display(Name = "Điện thoại người nhận")] public string? ReceiverPhone { get; set; }

    [Range(0, 100)]
    [Display(Name = "Thuế GTGT (%)")]
    public decimal VatPercent { get; set; } = 10;

    [StringLength(1000)][Display(Name = "Ghi chú")] public string? Notes { get; set; }

    [Display(Name = "Phụ trách")] public int? OwnerId { get; set; }

    public List<SalesLineInput> Lines { get; set; } = new();
}

/// <summary>Dòng phiếu kho nhập từ form</summary>
public class StockLineInput
{
    public int ProductId { get; set; }
    public decimal Quantity { get; set; }
    public decimal? CountedQty { get; set; }
    public decimal? UnitCost { get; set; }
}

public class StockDocInput
{
    public Models.Entities.StockDocKind Kind { get; set; }
    public int WarehouseId { get; set; }
    public int? ToWarehouseId { get; set; }
    public DateTime DocDate { get; set; } = DateTime.Today;
    /// <summary>Trả hàng nhà cung cấp</summary>
    public int? SupplierId { get; set; }
    public int? PurchaseOrderId { get; set; }
    public decimal VatPercent { get; set; } = 10;
    [StringLength(200)] public string? Partner { get; set; }
    [StringLength(500)] public string? Notes { get; set; }
    public List<StockLineInput> Lines { get; set; } = new();
}

/// <summary>Hàng hoá chọn trong phiếu kho</summary>
public record StockProductOption(int Id, string Code, string Name, string Unit);

public class PurchaseFormViewModel
{
    public int Id { get; set; }
    [Display(Name = "Số đơn mua")] public string? Number { get; set; }
    [Required(ErrorMessage = "Vui lòng chọn nhà cung cấp")][Display(Name = "Nhà cung cấp")] public int? SupplierId { get; set; }
    [DataType(DataType.Date)][Display(Name = "Ngày đặt")] public DateTime OrderDate { get; set; } = DateTime.Today;
    [DataType(DataType.Date)][Display(Name = "Ngày dự kiến nhận")] public DateTime? ExpectedDate { get; set; }
    [Required(ErrorMessage = "Vui lòng chọn kho nhận")][Display(Name = "Kho nhận")] public int? WarehouseId { get; set; }
    [Range(0, 100)][Display(Name = "Thuế GTGT (%)")] public decimal VatPercent { get; set; } = 10;
    [StringLength(1000)][Display(Name = "Ghi chú")] public string? Notes { get; set; }
    [Display(Name = "Người mua")] public int? OwnerId { get; set; }
    public List<SalesLineInput> Lines { get; set; } = new();
}

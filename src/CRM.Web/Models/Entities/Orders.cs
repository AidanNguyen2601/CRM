using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace CRM.Web.Models.Entities;

// Đơn hàng → Phiếu giao (xuất kho) → Hoá đơn; Kho, phiếu nhập / xuất / kiểm kê / chuyển kho, sổ biến động tồn

/// <summary>Kho hàng</summary>
public class Warehouse
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập mã kho"), StringLength(20)]
    [Display(Name = "Mã kho")]
    public string Code { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập tên kho"), StringLength(200)]
    [Display(Name = "Tên kho")]
    public string Name { get; set; } = string.Empty;

    [StringLength(300)][Display(Name = "Địa chỉ")] public string? Address { get; set; }

    [Display(Name = "Đang dùng")] public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

public enum SalesOrderStatus
{
    [Display(Name = "Nháp")] Draft = 1,
    [Display(Name = "Đã xác nhận")] Confirmed = 2,
    [Display(Name = "Giao một phần")] PartiallyDelivered = 3,
    [Display(Name = "Đã giao đủ")] Delivered = 4,
    [Display(Name = "Đã đóng")] Closed = 5,
    [Display(Name = "Đã hủy")] Cancelled = 9
}

/// <summary>Đơn hàng bán: lập từ báo giá đã chấp nhận / hợp đồng đã ký hoặc nhập tay; đơn giá là giá sau chiết khấu, trước thuế</summary>
public class SalesOrder : IOwned, IBranchScoped
{
    public int Id { get; set; }

    [Display(Name = "Đơn vị")]
    public int BranchId { get; set; }

    [Required, StringLength(30)]
    [Display(Name = "Số đơn hàng")]
    public string Number { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng chọn khách hàng")]
    [Display(Name = "Khách hàng")]
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }

    /// <summary>Tham chiếu (không khoá ngoại): báo giá, hợp đồng, cơ hội nguồn</summary>
    public int? QuoteId { get; set; }
    public int? ContractId { get; set; }
    public int? OpportunityId { get; set; }

    [DataType(DataType.Date)][Display(Name = "Ngày đặt hàng")] public DateTime OrderDate { get; set; } = DateTime.Today;
    [DataType(DataType.Date)][Display(Name = "Ngày giao yêu cầu")] public DateTime? RequestedDate { get; set; }

    [Display(Name = "Kho xuất")]
    public int? WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [StringLength(500)][Display(Name = "Địa chỉ giao hàng")] public string? ShippingAddress { get; set; }
    [StringLength(100)][Display(Name = "Người nhận")] public string? ReceiverName { get; set; }
    [StringLength(30)][Display(Name = "Điện thoại người nhận")] public string? ReceiverPhone { get; set; }

    [Display(Name = "Trạng thái")]
    public SalesOrderStatus Status { get; set; } = SalesOrderStatus.Draft;

    [Column(TypeName = "decimal(5,2)")]
    [Range(0, 100)]
    [Display(Name = "Thuế GTGT (%)")]
    public decimal VatPercent { get; set; } = 10;

    [Column(TypeName = "decimal(18,0)")][Display(Name = "Cộng tiền hàng")] public decimal SubTotal { get; set; }
    [Column(TypeName = "decimal(18,0)")][Display(Name = "Thuế GTGT")] public decimal VatAmount { get; set; }
    [Column(TypeName = "decimal(18,0)")][Display(Name = "Tổng giá trị")] public decimal Total { get; set; }

    [Display(Name = "Phụ trách")]
    public int? OwnerId { get; set; }
    public AppUser? Owner { get; set; }

    [StringLength(1000)][Display(Name = "Ghi chú")] public string? Notes { get; set; }
    [StringLength(500)][Display(Name = "Lý do hủy / đóng")] public string? CancelReason { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? ConfirmedAt { get; set; }
    public DateTime? ClosedAt { get; set; }

    public ICollection<SalesOrderLine> Lines { get; set; } = new List<SalesOrderLine>();

    [NotMapped] public bool IsEditable => Status == SalesOrderStatus.Draft;
    /// <summary>Đơn đang thực hiện: giữ hàng, giao hàng, xuất hoá đơn</summary>
    [NotMapped] public bool IsOpen => Status is SalesOrderStatus.Confirmed or SalesOrderStatus.PartiallyDelivered or SalesOrderStatus.Delivered;
    [NotMapped] public bool IsLate => Status is SalesOrderStatus.Confirmed or SalesOrderStatus.PartiallyDelivered && RequestedDate.HasValue && RequestedDate.Value.Date < DateTime.Today;

    public void Recalculate()
    {
        foreach (var l in Lines) l.Recalculate();
        SubTotal = Lines.Sum(l => l.LineTotal);
        VatAmount = Math.Round(SubTotal * VatPercent / 100m, 0);
        Total = SubTotal + VatAmount;
    }
}

public class SalesOrderLine : SalesLineBase
{
    public int SalesOrderId { get; set; }
    public SalesOrder? SalesOrder { get; set; }

    /// <summary>Hàng hoá có quản lý tồn kho (cần giao) – dịch vụ / dòng tự nhập thì không</summary>
    public bool IsStockItem { get; set; }

    /// <summary>Đã xuất kho (phiếu giao đang giao / đã giao) – tính lại từ phiếu giao</summary>
    [Column(TypeName = "decimal(18,2)")] public decimal DeliveredQty { get; set; }
    /// <summary>Đã lập hoá đơn (hoá đơn chưa hủy) – tính lại từ hoá đơn</summary>
    [Column(TypeName = "decimal(18,2)")] public decimal InvoicedQty { get; set; }

    [NotMapped] public decimal RemainingToDeliver => IsStockItem ? Math.Max(0, Quantity - DeliveredQty) : 0;
}

public enum DeliveryStatus
{
    [Display(Name = "Chờ xuất kho")] Draft = 1,
    [Display(Name = "Đang giao")] Shipped = 2,
    [Display(Name = "Đã giao")] Delivered = 3,
    [Display(Name = "Đã hủy")] Cancelled = 9
}

/// <summary>Phiếu giao hàng (xuất kho theo đơn hàng); giao nhiều đợt cho một đơn</summary>
public class Delivery
{
    public int Id { get; set; }

    [Required, StringLength(30)]
    [Display(Name = "Số phiếu giao")]
    public string Number { get; set; } = string.Empty;

    public int SalesOrderId { get; set; }
    public SalesOrder? SalesOrder { get; set; }

    [Display(Name = "Kho xuất")]
    public int WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Display(Name = "Trạng thái")]
    public DeliveryStatus Status { get; set; } = DeliveryStatus.Draft;

    [DataType(DataType.Date)][Display(Name = "Ngày giao dự kiến")] public DateTime PlannedDate { get; set; } = DateTime.Today;
    [Display(Name = "Xuất kho lúc")] public DateTime? ShippedAt { get; set; }
    [Display(Name = "Khách nhận lúc")] public DateTime? DeliveredAt { get; set; }

    [StringLength(100)][Display(Name = "Đơn vị vận chuyển")] public string? Carrier { get; set; }
    [StringLength(100)][Display(Name = "Mã vận đơn")] public string? TrackingNumber { get; set; }
    [StringLength(100)][Display(Name = "Người nhận hàng")] public string? ReceivedBy { get; set; }
    [StringLength(500)][Display(Name = "Ghi chú")] public string? Notes { get; set; }

    public int? ShippedById { get; set; }
    public int? DeliveredById { get; set; }
    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    public ICollection<DeliveryLine> Lines { get; set; } = new List<DeliveryLine>();

    /// <summary>Phiếu đã trừ kho (đang giao / đã giao)</summary>
    [NotMapped] public bool IsPosted => Status is DeliveryStatus.Shipped or DeliveryStatus.Delivered;
}

public class DeliveryLine
{
    public int Id { get; set; }
    public int DeliveryId { get; set; }
    public Delivery? Delivery { get; set; }

    public int SalesOrderLineId { get; set; }
    public SalesOrderLine? SalesOrderLine { get; set; }

    [Column(TypeName = "decimal(18,2)")] public decimal Quantity { get; set; }
}

public enum StockDocKind
{
    [Display(Name = "Nhập kho")] Receipt = 1,
    [Display(Name = "Xuất kho khác")] Issue = 2,
    [Display(Name = "Kiểm kê")] Adjustment = 3,
    [Display(Name = "Chuyển kho")] Transfer = 4,
    /// <summary>Hàng khách trả (từ khiếu nại) nhập lại kho</summary>
    [Display(Name = "Nhập hàng trả")] Return = 5,
    /// <summary>Trả hàng cho nhà cung cấp (giảm công nợ phải trả)</summary>
    [Display(Name = "Trả hàng nhà cung cấp")] SupplierReturn = 6
}

/// <summary>Phiếu kho (nhập mua, xuất khác, kiểm kê, chuyển kho) – ghi sổ ngay khi lưu, hủy bằng bút toán đảo</summary>
public class StockDocument
{
    public int Id { get; set; }

    [Required, StringLength(30)]
    [Display(Name = "Số phiếu")]
    public string Number { get; set; } = string.Empty;

    [Display(Name = "Loại phiếu")] public StockDocKind Kind { get; set; } = StockDocKind.Receipt;

    [Display(Name = "Kho")]
    public int WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Display(Name = "Kho nhận")]
    public int? ToWarehouseId { get; set; }
    public Warehouse? ToWarehouse { get; set; }

    [DataType(DataType.Date)][Display(Name = "Ngày chứng từ")] public DateTime DocDate { get; set; } = DateTime.Today;
    [StringLength(200)][Display(Name = "Nhà cung cấp / người nhận")] public string? Partner { get; set; }
    [StringLength(500)][Display(Name = "Ghi chú")] public string? Notes { get; set; }

    /// <summary>Chứng từ gốc (tham chiếu, không khoá ngoại): đơn mua hàng (phiếu nhập) / khiếu nại (nhập hàng trả, xuất hàng đổi)</summary>
    public int? PurchaseOrderId { get; set; }
    public int? ComplaintId { get; set; }
    /// <summary>Trả hàng nhà cung cấp: nhà cung cấp (tham chiếu) và giá trị hàng trả gồm VAT (giảm công nợ phải trả)</summary>
    public int? SupplierId { get; set; }
    [Column(TypeName = "decimal(18,0)")] public decimal? ReturnValue { get; set; }
    public bool IsCancelled { get; set; }
    public DateTime? CancelledAt { get; set; }
    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    public ICollection<StockDocumentLine> Lines { get; set; } = new List<StockDocumentLine>();
}

public class StockDocumentLine
{
    public int Id { get; set; }
    public int StockDocumentId { get; set; }
    public StockDocument? StockDocument { get; set; }

    public int ProductId { get; set; }
    public Product? Product { get; set; }

    /// <summary>Số lượng ghi sổ (kiểm kê: chênh lệch = thực tế − sổ sách, có thể âm)</summary>
    [Column(TypeName = "decimal(18,2)")] public decimal Quantity { get; set; }
    /// <summary>Kiểm kê: số lượng đếm thực tế</summary>
    [Column(TypeName = "decimal(18,2)")] public decimal? CountedQty { get; set; }
    /// <summary>Nhập kho: đơn giá nhập (cập nhật giá vốn bình quân)</summary>
    [Column(TypeName = "decimal(18,0)")] public decimal? UnitCost { get; set; }
    /// <summary>Dòng đơn mua / dòng hàng trả của khiếu nại (tham chiếu, không khoá ngoại)</summary>
    public int? PurchaseOrderLineId { get; set; }
    public int? ComplaintLineId { get; set; }
}

public enum StockMoveKind
{
    [Display(Name = "Nhập kho")] Receipt = 1,
    [Display(Name = "Xuất kho khác")] Issue = 2,
    [Display(Name = "Kiểm kê")] Adjustment = 3,
    [Display(Name = "Chuyển đi")] TransferOut = 4,
    [Display(Name = "Chuyển đến")] TransferIn = 5,
    [Display(Name = "Xuất giao hàng")] Delivery = 6,
    [Display(Name = "Hủy phiếu giao")] DeliveryReversal = 7,
    [Display(Name = "Hủy phiếu kho")] Cancellation = 8,
    [Display(Name = "Nhập hàng trả")] Return = 9,
    [Display(Name = "Trả hàng nhà cung cấp")] SupplierReturn = 10
}

/// <summary>Sổ biến động tồn kho (thẻ kho): số lượng có dấu (+ nhập, − xuất); tồn = tổng</summary>
public class StockMovement
{
    public int Id { get; set; }

    public int WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    public int ProductId { get; set; }
    public Product? Product { get; set; }

    [Column(TypeName = "decimal(18,2)")] public decimal Quantity { get; set; }
    public StockMoveKind Kind { get; set; }
    public DateTime MoveDate { get; set; } = DateTime.Today;

    /// <summary>Chứng từ gốc (không khoá ngoại)</summary>
    public int? StockDocumentId { get; set; }
    public int? DeliveryId { get; set; }

    [StringLength(300)] public string? Note { get; set; }
    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

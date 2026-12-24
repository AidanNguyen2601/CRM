using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace CRM.Web.Models.Entities;

// Mua hàng: Nhà cung cấp → Đơn mua hàng (duyệt) → Nhận hàng (phiếu nhập kho) → Trả tiền nhà cung cấp (công nợ phải trả)

/// <summary>Nhà cung cấp</summary>
public class Supplier
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập mã nhà cung cấp"), StringLength(20)]
    [Display(Name = "Mã nhà cung cấp")]
    public string Code { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập tên nhà cung cấp"), StringLength(200)]
    [Display(Name = "Tên nhà cung cấp")]
    public string Name { get; set; } = string.Empty;

    [StringLength(20)][Display(Name = "Mã số thuế")] public string? TaxCode { get; set; }
    [StringLength(100)][Display(Name = "Người liên hệ")] public string? ContactName { get; set; }
    [StringLength(30)][Display(Name = "Điện thoại")] public string? Phone { get; set; }
    [EmailAddress(ErrorMessage = "Email không hợp lệ"), StringLength(150)][Display(Name = "Email")] public string? Email { get; set; }
    [StringLength(300)][Display(Name = "Địa chỉ")] public string? Address { get; set; }
    [StringLength(200)][Display(Name = "Tài khoản ngân hàng")] public string? BankAccount { get; set; }

    [Range(0, 365)][Display(Name = "Hạn thanh toán (ngày)")] public int PaymentTermDays { get; set; } = 30;

    [StringLength(1000)][Display(Name = "Ghi chú")] public string? Notes { get; set; }
    [Display(Name = "Đang giao dịch")] public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

public enum PurchaseStatus
{
    [Display(Name = "Nháp")] Draft = 1,
    [Display(Name = "Chờ duyệt")] Pending = 2,
    [Display(Name = "Đã đặt hàng")] Ordered = 3,
    [Display(Name = "Nhận một phần")] PartiallyReceived = 4,
    [Display(Name = "Đã nhận đủ")] Received = 5,
    [Display(Name = "Đã đóng")] Closed = 6,
    [Display(Name = "Đã hủy")] Cancelled = 9
}

/// <summary>Đơn mua hàng gửi nhà cung cấp; đơn giá mua trước thuế (giá vốn khi nhập kho)</summary>
public class PurchaseOrder
{
    public int Id { get; set; }

    [Required, StringLength(30)]
    [Display(Name = "Số đơn mua")]
    public string Number { get; set; } = string.Empty;

    [Display(Name = "Nhà cung cấp")]
    public int SupplierId { get; set; }
    public Supplier? Supplier { get; set; }

    [DataType(DataType.Date)][Display(Name = "Ngày đặt")] public DateTime OrderDate { get; set; } = DateTime.Today;
    [DataType(DataType.Date)][Display(Name = "Ngày dự kiến nhận")] public DateTime? ExpectedDate { get; set; }

    [Display(Name = "Kho nhận")]
    public int WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Display(Name = "Trạng thái")] public PurchaseStatus Status { get; set; } = PurchaseStatus.Draft;

    [Column(TypeName = "decimal(5,2)")]
    [Range(0, 100)]
    [Display(Name = "Thuế GTGT (%)")]
    public decimal VatPercent { get; set; } = 10;

    [Column(TypeName = "decimal(18,0)")][Display(Name = "Cộng tiền hàng")] public decimal SubTotal { get; set; }
    [Column(TypeName = "decimal(18,0)")][Display(Name = "Thuế GTGT")] public decimal VatAmount { get; set; }
    [Column(TypeName = "decimal(18,0)")][Display(Name = "Tổng giá trị")] public decimal Total { get; set; }

    [StringLength(50)][Display(Name = "Số hoá đơn nhà cung cấp")] public string? SupplierInvoiceNo { get; set; }

    [Display(Name = "Người mua")]
    public int? OwnerId { get; set; }
    public AppUser? Owner { get; set; }

    [StringLength(1000)][Display(Name = "Ghi chú")] public string? Notes { get; set; }
    [StringLength(500)][Display(Name = "Lý do từ chối / hủy")] public string? RejectReason { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? OrderedAt { get; set; }
    public DateTime? ClosedAt { get; set; }

    public ICollection<PurchaseOrderLine> Lines { get; set; } = new List<PurchaseOrderLine>();

    [NotMapped] public bool IsEditable => Status == PurchaseStatus.Draft;
    /// <summary>Đơn đang chờ hàng về</summary>
    [NotMapped] public bool IsOpen => Status is PurchaseStatus.Ordered or PurchaseStatus.PartiallyReceived;
    [NotMapped] public bool IsLate => IsOpen && ExpectedDate.HasValue && ExpectedDate.Value.Date < DateTime.Today;
    /// <summary>Giá trị hàng đã nhận (gồm VAT) = công nợ phải trả phát sinh</summary>
    [NotMapped] public decimal ReceivedValue => Math.Round(Lines.Sum(l => Math.Min(l.ReceivedQty, l.Quantity) * l.UnitPrice) * (1 + VatPercent / 100m), 0);

    public void Recalculate()
    {
        foreach (var l in Lines) l.LineTotal = Math.Round(l.Quantity * l.UnitPrice, 0);
        SubTotal = Lines.Sum(l => l.LineTotal);
        VatAmount = Math.Round(SubTotal * VatPercent / 100m, 0);
        Total = SubTotal + VatAmount;
    }
}

public class PurchaseOrderLine
{
    public int Id { get; set; }
    public int PurchaseOrderId { get; set; }
    public PurchaseOrder? PurchaseOrder { get; set; }

    public int ProductId { get; set; }
    public Product? Product { get; set; }

    [Required, StringLength(300)] public string Description { get; set; } = string.Empty;
    [StringLength(30)] public string? Unit { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal Quantity { get; set; }
    [Column(TypeName = "decimal(18,0)")] public decimal UnitPrice { get; set; }
    [Column(TypeName = "decimal(18,0)")] public decimal LineTotal { get; set; }
    /// <summary>Đã nhận (phiếu nhập kho chưa hủy) – tính lại từ phiếu kho</summary>
    [Column(TypeName = "decimal(18,2)")] public decimal ReceivedQty { get; set; }
    public int SortOrder { get; set; }

    [NotMapped] public decimal Remaining => Math.Max(0, Quantity - ReceivedQty);
}

/// <summary>Phiếu chi trả nhà cung cấp</summary>
public class SupplierPayment
{
    public int Id { get; set; }

    [Required, StringLength(30)]
    [Display(Name = "Số phiếu chi")]
    public string Number { get; set; } = string.Empty;

    public int SupplierId { get; set; }
    public Supplier? Supplier { get; set; }

    /// <summary>Đơn mua được trả (tham chiếu, không khoá ngoại); null = trả chung cho nhà cung cấp</summary>
    [Display(Name = "Đơn mua")]
    public int? PurchaseOrderId { get; set; }

    [DataType(DataType.Date)][Display(Name = "Ngày chi")] public DateTime PaymentDate { get; set; } = DateTime.Today;

    [Column(TypeName = "decimal(18,0)")]
    [Range(1, 1_000_000_000_000)]
    [Display(Name = "Số tiền")]
    public decimal Amount { get; set; }

    [StringLength(100)][Display(Name = "Phương thức")] public string? Method { get; set; }
    [StringLength(100)][Display(Name = "Số chứng từ / UNC")] public string? Reference { get; set; }
    [StringLength(500)][Display(Name = "Ghi chú")] public string? Notes { get; set; }

    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

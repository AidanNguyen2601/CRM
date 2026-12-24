using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using CRM.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

/// <summary>Tồn kho, thẻ kho, phiếu nhập / xuất / kiểm kê / chuyển kho, danh mục kho</summary>
public class StockController : CrmControllerBase
{
    private readonly InventoryService _svc;
    public StockController(CrmDbContext db, InventoryService svc) : base(db) => _svc = svc;

    private async Task<List<KeyValuePair<int, string>>> WarehousesAsync(bool activeOnly = true) =>
        await Db.Warehouses.Where(w => !activeOnly || w.IsActive).OrderBy(w => w.Code).Select(w => new KeyValuePair<int, string>(w.Id, w.Code + " – " + w.Name)).ToListAsync();

    public async Task<IActionResult> Index(int? warehouseId, string? q, bool low = false)
    {
        ViewBag.Warehouses = await WarehousesAsync(false);
        ViewBag.WarehouseId = warehouseId; ViewBag.Q = q; ViewBag.Low = low;
        var rows = await _svc.RowsAsync(warehouseId, q, false);
        ViewBag.LowCount = rows.Count(r => r.IsLow || r.Available < 0);
        ViewBag.OnOrder = await HttpContext.RequestServices.GetRequiredService<PurchaseService>().OnOrderAsync();
        return View(low ? rows.Where(r => r.IsLow || r.Available < 0).ToList() : rows);
    }

    /// <summary>Thẻ kho: biến động và tồn luỹ kế của một mặt hàng</summary>
    public async Task<IActionResult> Card(int productId, int? warehouseId, DateTime? from, DateTime? to)
    {
        var p = await Db.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == productId);
        if (p == null) return NotFound();
        var f = (from ?? DateTime.Today.AddMonths(-3)).Date; var t = (to ?? DateTime.Today).Date;
        var q = Db.StockMovements.Where(m => m.ProductId == productId);
        if (warehouseId.HasValue) q = q.Where(m => m.WarehouseId == warehouseId);
        ViewBag.Opening = await q.Where(m => m.MoveDate < f).SumAsync(m => (decimal?)m.Quantity) ?? 0;
        ViewBag.Moves = await q.Include(m => m.Warehouse).AsNoTracking().Where(m => m.MoveDate >= f && m.MoveDate <= t).OrderBy(m => m.MoveDate).ThenBy(m => m.Id).ToListAsync();
        ViewBag.Warehouses = await WarehousesAsync(false);
        ViewBag.WarehouseId = warehouseId; ViewBag.From = f; ViewBag.To = t;
        var on = await _svc.OnHandAsync(new[] { productId });
        ViewBag.ByWarehouse = on.Where(x => x.Value != 0).ToDictionary(x => x.Key.Warehouse, x => x.Value);
        return View(p);
    }

    public async Task<IActionResult> Documents(StockDocKind? kind, int page = 1)
    {
        var list = Db.StockDocuments.AsQueryable();
        if (kind.HasValue) list = list.Where(d => d.Kind == kind);
        const int size = 30;
        var total = await list.CountAsync();
        var rows = await list.Include(d => d.Warehouse).Include(d => d.ToWarehouse).Include(d => d.Lines).AsNoTracking()
            .OrderByDescending(d => d.DocDate).ThenByDescending(d => d.Id).Skip((Math.Max(1, page) - 1) * size).Take(size).ToListAsync();
        ViewBag.Kind = kind;
        return View(new PagedList<StockDocument>(rows, total, Math.Max(1, page), size));
    }

    public async Task<IActionResult> Create(StockDocKind kind = StockDocKind.Receipt, int? warehouseId = null, int? supplierId = null, int? purchaseOrderId = null)
    {
        if (kind == StockDocKind.Return) return BadRequest();
        var whs = await WarehousesAsync();
        if (whs.Count == 0) { TempData["Error"] = I18n.T("Chưa có kho – quản lý thêm kho trước."); return RedirectToAction(nameof(Warehouses)); }
        var w = warehouseId ?? whs[0].Key;
        var input = new StockDocInput { Kind = kind, WarehouseId = w };
        if (kind == StockDocKind.Adjustment)
        {
            // Kiểm kê: liệt kê hàng đang kinh doanh / còn tồn của kho, điền sẵn số sổ sách
            var rows = await _svc.RowsAsync(w, null, false);
            ViewBag.Book = rows.ToDictionary(r => r.ProductId, r => r.OnHand);
            input.Lines = rows.Select(r => new StockLineInput { ProductId = r.ProductId, CountedQty = r.OnHand }).ToList();
        }
        if (kind == StockDocKind.SupplierReturn)
        {
            input.SupplierId = supplierId;
            if (purchaseOrderId.HasValue)
            {
                // Theo đơn mua: điền sẵn các mặt hàng đã nhận, giá trả = giá mua, số lượng để 0
                var po = await Db.PurchaseOrders.Include(p => p.Lines).AsNoTracking().FirstOrDefaultAsync(p => p.Id == purchaseOrderId);
                if (po == null) return NotFound();
                var back = await HttpContext.RequestServices.GetRequiredService<PurchaseService>().ReturnedToSupplierAsync(po.Id);
                input.SupplierId = po.SupplierId; input.PurchaseOrderId = po.Id; input.VatPercent = po.VatPercent; input.WarehouseId = warehouseId ?? po.WarehouseId;
                input.Lines = po.Lines.Where(l => l.ReceivedQty > back.GetValueOrDefault(l.Id)).OrderBy(l => l.SortOrder).Select(l => new StockLineInput { ProductId = l.ProductId, Quantity = 0, UnitCost = l.UnitPrice }).ToList();
                await LoadPoReturnInfoAsync(po.Id);
            }
            await LoadSuppliersAsync();
        }
        await LoadFormAsync();
        ViewBag.Warehouses = whs;
        return View("DocumentForm", input);
    }

    /// <summary>Trả hàng theo đơn mua: số còn được trả từng mặt hàng (đã nhận − đã trả)</summary>
    private async Task LoadPoReturnInfoAsync(int purchaseOrderId)
    {
        var po = await Db.PurchaseOrders.Include(p => p.Lines).AsNoTracking().FirstAsync(p => p.Id == purchaseOrderId);
        var back = await HttpContext.RequestServices.GetRequiredService<PurchaseService>().ReturnedToSupplierAsync(po.Id);
        ViewBag.PoRoom = po.Lines.GroupBy(l => l.ProductId).ToDictionary(g => g.Key, g => g.Sum(l => l.ReceivedQty - back.GetValueOrDefault(l.Id)));
        ViewBag.PoInfo = I18n.T("Theo đơn mua {0} · VAT {1}%", po.Number, po.VatPercent.ToString("0.##"));
    }

    private async Task LoadSuppliersAsync() =>
        ViewBag.Suppliers = await Db.Suppliers.AsNoTracking().OrderBy(s => s.Name).Select(s => new KeyValuePair<int, string>(s.Id, s.Code + " – " + s.Name)).ToListAsync();

    private async Task LoadFormAsync() =>
        ViewBag.Products = await Db.Products.AsNoTracking().Where(p => p.Type == ProductType.Goods && p.IsActive).OrderBy(p => p.Code)
            .Select(p => new StockProductOption(p.Id, p.Code, p.Name, p.Unit)).ToListAsync();

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(StockDocInput input)
    {
        // Nhập hàng trả chỉ lập từ khiếu nại
        if (input.Kind == StockDocKind.Return) return BadRequest();
        var doc = new StockDocument
        {
            Kind = input.Kind, WarehouseId = input.WarehouseId, ToWarehouseId = input.ToWarehouseId, DocDate = input.DocDate, Partner = input.Partner?.Trim(), Notes = input.Notes?.Trim(),
            Lines = input.Lines.Select(l => new StockDocumentLine { ProductId = l.ProductId, Quantity = Math.Round(l.Quantity, 2), CountedQty = l.CountedQty.HasValue ? Math.Round(l.CountedQty.Value, 2) : null, UnitCost = l.UnitCost.HasValue ? Math.Round(l.UnitCost.Value, 0) : null }).ToList()
        };
        string? err;
        if (input.Kind == StockDocKind.SupplierReturn)
        {
            var (srDoc, srErr) = await HttpContext.RequestServices.GetRequiredService<PurchaseService>().SupplierReturnAsync(input.SupplierId ?? 0, input.PurchaseOrderId, input.WarehouseId, input.DocDate,
                input.VatPercent, input.Lines.Select(l => new SupplierReturnLine(l.ProductId, l.Quantity, l.UnitCost)), input.Notes, CurrentUserId);
            err = srErr;
            if (srDoc != null) doc = srDoc;
        }
        else err = await _svc.PostAsync(doc, CurrentUserId);
        if (err != null)
        {
            ModelState.AddModelError(string.Empty, err);
            await LoadFormAsync();
            if (input.Kind == StockDocKind.SupplierReturn) await LoadSuppliersAsync();
            if (input.Kind == StockDocKind.SupplierReturn && input.PurchaseOrderId.HasValue && await Db.PurchaseOrders.AnyAsync(p => p.Id == input.PurchaseOrderId)) await LoadPoReturnInfoAsync(input.PurchaseOrderId.Value);
            ViewBag.Warehouses = await WarehousesAsync();
            if (input.Kind == StockDocKind.Adjustment) ViewBag.Book = (await _svc.RowsAsync(input.WarehouseId, null, false)).ToDictionary(r => r.ProductId, r => r.OnHand);
            return View("DocumentForm", input);
        }
        TempData["Success"] = I18n.T("Đã ghi sổ phiếu {0}.", doc.Number);
        return RedirectToAction(nameof(Document), new { id = doc.Id });
    }

    public async Task<IActionResult> Document(int id)
    {
        var d = await Db.StockDocuments.Include(x => x.Warehouse).Include(x => x.ToWarehouse).Include(x => x.Lines).ThenInclude(l => l.Product).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (d == null) return NotFound();
        ViewBag.CreatedBy = d.CreatedById.HasValue ? await Db.Users.Where(u => u.Id == d.CreatedById).Select(u => u.FullName).FirstOrDefaultAsync() : null;
        return View(d);
    }

    [Authorize(Roles = AppRoles.ManagerGroup)]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelDocument(int id)
    {
        var d = await Db.StockDocuments.FirstOrDefaultAsync(x => x.Id == id);
        if (d == null) return NotFound();
        var err = await _svc.CancelAsync(d, CurrentUserId);
        if (err != null) TempData["Error"] = err;
        else
        {
            TempData["Success"] = I18n.T("Đã hủy phiếu {0} (ghi bút toán đảo).", d.Number);
            if (d.PurchaseOrderId.HasValue) await HttpContext.RequestServices.GetRequiredService<PurchaseService>().RefreshAsync(d.PurchaseOrderId.Value);
        }
        return RedirectToAction(nameof(Document), new { id });
    }

    public async Task<IActionResult> Warehouses() =>
        View(await Db.Warehouses.AsNoTracking().OrderBy(w => w.Code).ToListAsync());

    [Authorize(Roles = AppRoles.ManagerGroup)]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveWarehouse(Warehouse model)
    {
        model.Code = (model.Code ?? "").Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(model.Code) || string.IsNullOrWhiteSpace(model.Name)) TempData["Error"] = I18n.T("Nhập mã và tên kho.");
        else if (await Db.Warehouses.AnyAsync(w => w.Code == model.Code && w.Id != model.Id)) TempData["Error"] = I18n.T("Mã kho đã tồn tại.");
        else
        {
            var w = model.Id == 0 ? new Warehouse { CreatedAt = DateTime.Now } : await Db.Warehouses.FindAsync(model.Id);
            if (w == null) return NotFound();
            if (model.Id == 0) Db.Warehouses.Add(w);
            w.Code = model.Code.Length > 20 ? model.Code[..20] : model.Code; w.Name = model.Name.Trim(); w.Address = model.Address?.Trim(); w.IsActive = model.IsActive;
            await Db.SaveChangesAsync();
            TempData["Success"] = I18n.T("Đã lưu kho {0}.", w.Name);
        }
        return RedirectToAction(nameof(Warehouses));
    }

    [Authorize(Roles = AppRoles.ManagerGroup)]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteWarehouse(int id)
    {
        var w = await Db.Warehouses.FindAsync(id);
        if (w == null) return NotFound();
        if (await Db.StockMovements.AnyAsync(m => m.WarehouseId == id) || await Db.SalesOrders.IgnoreQueryFilters().AnyAsync(o => o.WarehouseId == id)
            || await Db.Deliveries.AnyAsync(d => d.WarehouseId == id) || await Db.PurchaseOrders.AnyAsync(p => p.WarehouseId == id) || await Db.StockDocuments.AnyAsync(d => d.WarehouseId == id || d.ToWarehouseId == id))
            TempData["Error"] = I18n.T("Kho đã có chứng từ – bỏ chọn Đang dùng thay vì xoá.");
        else { Db.Warehouses.Remove(w); await Db.SaveChangesAsync(); TempData["Success"] = I18n.T("Đã xoá kho {0}.", w.Name); }
        return RedirectToAction(nameof(Warehouses));
    }
}

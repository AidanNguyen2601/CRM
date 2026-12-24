using System.Text.Json;
using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using CRM.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

/// <summary>Đơn mua hàng: lập (tay / từ gợi ý đặt hàng) → gửi duyệt / đặt hàng → nhận hàng nhiều đợt → trả tiền → đóng</summary>
public class PurchasesController : CrmControllerBase
{
    private readonly PurchaseService _svc;
    public PurchasesController(CrmDbContext db, PurchaseService svc) : base(db) => _svc = svc;

    public async Task<IActionResult> Index(string? tab, int? supplierId, string? q, int page = 1)
    {
        var list = Db.PurchaseOrders.AsQueryable();
        if (supplierId.HasValue) list = list.Where(p => p.SupplierId == supplierId);
        if (!string.IsNullOrWhiteSpace(q)) { var k = q.Trim(); list = list.Where(p => p.Number.Contains(k) || p.Supplier!.Name.Contains(k) || p.SupplierInvoiceNo == k); }
        var today = DateTime.Today;
        ViewBag.Counts = await list.GroupBy(p => p.Status).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        ViewBag.Late = await list.CountAsync(p => (p.Status == PurchaseStatus.Ordered || p.Status == PurchaseStatus.PartiallyReceived) && p.ExpectedDate < today);
        ViewBag.OnOrderValue = await list.Where(p => p.Status == PurchaseStatus.Ordered || p.Status == PurchaseStatus.PartiallyReceived)
            .SelectMany(p => p.Lines).SumAsync(l => (decimal?)((l.Quantity - l.ReceivedQty) * l.UnitPrice)) ?? 0;
        list = (tab ?? "open") switch
        {
            "open" => list.Where(p => p.Status == PurchaseStatus.Ordered || p.Status == PurchaseStatus.PartiallyReceived),
            "late" => list.Where(p => (p.Status == PurchaseStatus.Ordered || p.Status == PurchaseStatus.PartiallyReceived) && p.ExpectedDate < today),
            "draft" => list.Where(p => p.Status == PurchaseStatus.Draft || p.Status == PurchaseStatus.Pending),
            "done" => list.Where(p => p.Status == PurchaseStatus.Received || p.Status == PurchaseStatus.Closed),
            "cancelled" => list.Where(p => p.Status == PurchaseStatus.Cancelled),
            _ => list
        };
        const int size = 30;
        var total = await list.CountAsync();
        var rows = await list.Include(p => p.Supplier).Include(p => p.Warehouse).Include(p => p.Lines).AsNoTracking()
            .OrderByDescending(p => p.OrderDate).ThenByDescending(p => p.Id).Skip((Math.Max(1, page) - 1) * size).Take(size).ToListAsync();
        ViewBag.Tab = tab ?? "open"; ViewBag.Q = q; ViewBag.SupplierId = supplierId;
        return View(new PagedList<PurchaseOrder>(rows, total, Math.Max(1, page), size));
    }

    public async Task<IActionResult> Create(int? supplierId)
    {
        var vm = new PurchaseFormViewModel { SupplierId = supplierId, OwnerId = CurrentUserId, ExpectedDate = DateTime.Today.AddDays(7) };
        vm.WarehouseId = await Db.Warehouses.Where(w => w.IsActive).OrderBy(w => w.Id).Select(w => (int?)w.Id).FirstOrDefaultAsync();
        vm.Lines.Add(new SalesLineInput());
        await LoadAsync(vm);
        return View("Form", vm);
    }

    public async Task<IActionResult> Edit(int id)
    {
        var p = await Db.PurchaseOrders.Include(x => x.Lines).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (p == null) return NotFound();
        if (!p.IsEditable) { TempData["Error"] = I18n.T("Chỉ sửa được đơn mua nháp."); return RedirectToAction(nameof(Details), new { id }); }
        var vm = new PurchaseFormViewModel
        {
            Id = p.Id, Number = p.Number, SupplierId = p.SupplierId, OrderDate = p.OrderDate, ExpectedDate = p.ExpectedDate, WarehouseId = p.WarehouseId,
            VatPercent = Math.Round(p.VatPercent, 0), Notes = p.Notes, OwnerId = p.OwnerId,
            Lines = p.Lines.OrderBy(l => l.SortOrder).Select(l => new SalesLineInput { ProductId = l.ProductId, Description = l.Description, Unit = l.Unit, Quantity = l.Quantity, UnitPrice = l.UnitPrice }).ToList()
        };
        if (vm.Lines.Count == 0) vm.Lines.Add(new SalesLineInput());
        await LoadAsync(vm);
        return View("Form", vm);
    }

    private async Task LoadAsync(PurchaseFormViewModel vm)
    {
        ViewBag.Suppliers = new SelectList(await Db.Suppliers.Where(s => s.IsActive || s.Id == vm.SupplierId).OrderBy(s => s.Name).Select(s => new { s.Id, Name = s.Code + " – " + s.Name }).ToListAsync(), "Id", "Name", vm.SupplierId);
        ViewBag.Warehouses = new SelectList(await Db.Warehouses.Where(w => w.IsActive || w.Id == vm.WarehouseId).OrderBy(w => w.Code).Select(w => new { w.Id, Name = w.Code + " – " + w.Name }).ToListAsync(), "Id", "Name", vm.WarehouseId);
        await LoadOwnersAsync(vm.OwnerId);
        // Bảng dòng hàng: chỉ hàng hoá, đơn giá gợi ý = giá vốn hiện tại
        ViewBag.ProductsJson = JsonSerializer.Serialize(await Db.Products.Where(p => p.IsActive && p.Type == ProductType.Goods).OrderBy(p => p.Code)
            .Select(p => new { id = p.Id, code = p.Code, name = p.Name, unit = p.Unit, price = p.CostPrice, vat = p.VatPercent }).ToListAsync());
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(PurchaseFormViewModel vm, bool submit = false)
    {
        vm.Lines = vm.Lines.Where(l => !string.IsNullOrWhiteSpace(l.Description) || l.ProductId.HasValue).ToList();
        ModelState.Clear();
        TryValidateModel(vm);
        var lines = vm.Lines.Select((l, i) => new PurchaseOrderLine { ProductId = l.ProductId ?? 0, Description = (l.Description ?? "").Trim(), Unit = l.Unit, Quantity = l.Quantity, UnitPrice = Math.Round(l.UnitPrice, 0), SortOrder = i + 1 }).ToList();
        if (await _svc.ValidateLinesAsync(lines) is { } lerr) ModelState.AddModelError(string.Empty, lerr);
        if (vm.SupplierId.HasValue && !await Db.Suppliers.AnyAsync(s => s.Id == vm.SupplierId)) ModelState.AddModelError(nameof(vm.SupplierId), I18n.T("Không tìm thấy nhà cung cấp."));
        if (vm.WarehouseId.HasValue && !await Db.Warehouses.AnyAsync(w => w.Id == vm.WarehouseId && w.IsActive)) ModelState.AddModelError(nameof(vm.WarehouseId), I18n.T("Chọn kho."));
        if (vm.ExpectedDate.HasValue && vm.ExpectedDate < vm.OrderDate) ModelState.AddModelError(nameof(vm.ExpectedDate), I18n.T("Ngày dự kiến nhận phải từ ngày đặt"));
        if (!ModelState.IsValid)
        {
            if (vm.Lines.Count == 0) vm.Lines.Add(new SalesLineInput());
            await LoadAsync(vm);
            return View("Form", vm);
        }
        PurchaseOrder p;
        if (vm.Id == 0) { p = new PurchaseOrder { Number = await _svc.NextOrderNumberAsync(), CreatedAt = DateTime.Now }; Db.PurchaseOrders.Add(p); }
        else
        {
            p = await Db.PurchaseOrders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == vm.Id) ?? throw new InvalidOperationException();
            if (!p.IsEditable) return BadRequest();
            Db.PurchaseOrderLines.RemoveRange(p.Lines);
            p.Lines.Clear();
        }
        p.SupplierId = vm.SupplierId!.Value; p.OrderDate = vm.OrderDate.Date; p.ExpectedDate = vm.ExpectedDate?.Date; p.WarehouseId = vm.WarehouseId!.Value;
        p.VatPercent = vm.VatPercent; p.Notes = vm.Notes; p.OwnerId = vm.Id == 0 ? ResolveOwner(vm.OwnerId) : KeepOwner(p.OwnerId, vm.OwnerId);
        foreach (var l in lines) p.Lines.Add(l);
        p.Recalculate();
        await Db.SaveChangesAsync();
        if (submit) return await SubmitInternal(p);
        TempData["Success"] = I18n.T("Đã lưu đơn mua {0}.", p.Number);
        return RedirectToAction(nameof(Details), new { id = p.Id });
    }

    private async Task<IActionResult> SubmitInternal(PurchaseOrder p)
    {
        var err = await _svc.SubmitAsync(p, CurrentUserId);
        if (err != null) TempData["Error"] = err;
        else TempData["Success"] = p.Status == PurchaseStatus.Ordered ? I18n.T("Đơn mua {0} đã chuyển Đã đặt hàng (không cần duyệt).", p.Number) : I18n.T("Đã gửi duyệt đơn mua {0}.", p.Number);
        return RedirectToAction(nameof(Details), new { id = p.Id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Submit(int id)
    {
        var p = await Db.PurchaseOrders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id);
        return p == null ? NotFound() : await SubmitInternal(p);
    }

    public async Task<IActionResult> Details(int id)
    {
        var p = await Db.PurchaseOrders.Include(x => x.Supplier).Include(x => x.Warehouse).Include(x => x.Owner).Include(x => x.Lines).ThenInclude(l => l.Product)
            .AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (p == null) return NotFound();
        ViewBag.Receipts = await Db.StockDocuments.Include(d => d.Warehouse).Include(d => d.Lines).AsNoTracking().Where(d => d.PurchaseOrderId == id).OrderByDescending(d => d.Id).ToListAsync();
        ViewBag.Payments = await Db.SupplierPayments.AsNoTracking().Where(x => x.PurchaseOrderId == id).OrderBy(x => x.PaymentDate).ToListAsync();
        ViewBag.Request = await HttpContext.RequestServices.GetRequiredService<ApprovalService>().LatestAsync(ApprovalKind.Purchase, nameof(PurchaseOrder), id);
        ViewBag.Warehouses = await Db.Warehouses.Where(w => w.IsActive).OrderBy(w => w.Code).Select(w => new KeyValuePair<int, string>(w.Id, w.Code + " – " + w.Name)).ToListAsync();
        return View(p);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Receive(int id, int warehouseId, DateTime? docDate, string? supplierInvoiceNo, string? notes, Dictionary<int, decimal> qty)
    {
        var p = await Db.PurchaseOrders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id);
        if (p == null) return NotFound();
        var (doc, err) = await _svc.ReceiveAsync(p, warehouseId, docDate ?? DateTime.Today, qty, supplierInvoiceNo, notes, CurrentUserId);
        if (err != null) TempData["Error"] = err; else TempData["Success"] = I18n.T("Đã nhận hàng, ghi sổ phiếu nhập {0}.", doc!.Number);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Close(int id, string? reason)
    {
        var p = await Db.PurchaseOrders.FirstOrDefaultAsync(x => x.Id == id);
        if (p == null) return NotFound();
        var err = await _svc.CloseAsync(p, reason);
        if (err != null) TempData["Error"] = err; else TempData["Success"] = I18n.T("Đã đóng đơn mua {0}.", p.Number);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id, string? reason)
    {
        var p = await Db.PurchaseOrders.FirstOrDefaultAsync(x => x.Id == id);
        if (p == null) return NotFound();
        var err = await _svc.CancelAsync(p, reason);
        if (err != null) TempData["Error"] = err; else TempData["Success"] = I18n.T("Đã hủy đơn mua {0}.", p.Number);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var p = await Db.PurchaseOrders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id);
        if (p == null) return NotFound();
        if (!p.IsEditable) { TempData["Error"] = I18n.T("Chỉ xoá được đơn mua nháp."); return RedirectToAction(nameof(Details), new { id }); }
        Db.PurchaseOrderLines.RemoveRange(p.Lines);
        Db.PurchaseOrders.Remove(p);
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã xoá đơn mua {0}.", p.Number);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Gợi ý đặt hàng: hàng dưới tồn tối thiểu (tính cả hàng đang về)</summary>
    public async Task<IActionResult> Reorder()
    {
        ViewBag.Suppliers = await Db.Suppliers.Where(s => s.IsActive).OrderBy(s => s.Name).Select(s => new KeyValuePair<int, string>(s.Id, s.Code + " – " + s.Name)).ToListAsync();
        ViewBag.Warehouses = await Db.Warehouses.Where(w => w.IsActive).OrderBy(w => w.Code).Select(w => new KeyValuePair<int, string>(w.Id, w.Code + " – " + w.Name)).ToListAsync();
        return View(await _svc.ReorderAsync());
    }

    /// <summary>Lập đơn mua nháp từ các dòng gợi ý được chọn (pick[mã hàng] = số lượng)</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> FromReorder(int supplierId, int warehouseId, int[] productId, Dictionary<int, decimal> qty)
    {
        if (!await Db.Suppliers.AnyAsync(s => s.Id == supplierId) || !await Db.Warehouses.AnyAsync(w => w.Id == warehouseId && w.IsActive))
        { TempData["Error"] = I18n.T("Chọn nhà cung cấp và kho nhận."); return RedirectToAction(nameof(Reorder)); }
        var picked = productId.Distinct().Where(id => qty.TryGetValue(id, out var q) && q > 0).ToList();
        var suggestions = (await _svc.ReorderAsync()).ToDictionary(r => r.ProductId);
        var products = await Db.Products.Where(p => picked.Contains(p.Id) && p.Type == ProductType.Goods).ToListAsync();
        if (products.Count == 0) { TempData["Error"] = I18n.T("Chọn ít nhất một mặt hàng và nhập số lượng."); return RedirectToAction(nameof(Reorder)); }
        var p = new PurchaseOrder { Number = await _svc.NextOrderNumberAsync(), SupplierId = supplierId, WarehouseId = warehouseId, OwnerId = CurrentUserId, ExpectedDate = DateTime.Today.AddDays(7), CreatedAt = DateTime.Now,
            Notes = I18n.T("Lập từ gợi ý đặt hàng (hàng dưới tồn tối thiểu)") };
        var sort = 1;
        foreach (var pr in products.OrderBy(x => x.Name))
            p.Lines.Add(new PurchaseOrderLine { ProductId = pr.Id, Description = pr.Name, Unit = pr.Unit, Quantity = Math.Round(qty[pr.Id], 2), UnitPrice = suggestions.TryGetValue(pr.Id, out var s) && s.LastSupplierId == supplierId ? s.LastPrice : pr.CostPrice, SortOrder = sort++ });
        p.Recalculate();
        Db.PurchaseOrders.Add(p);
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã lập đơn mua nháp {0} – kiểm tra giá, rồi gửi duyệt / đặt hàng.", p.Number);
        return RedirectToAction(nameof(Details), new { id = p.Id });
    }
}

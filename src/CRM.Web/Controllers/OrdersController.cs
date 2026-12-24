using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using CRM.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

/// <summary>Đơn hàng bán: lập từ báo giá / hợp đồng hoặc nhập tay → xác nhận (giữ hàng) → giao nhiều đợt → lập hoá đơn → đóng</summary>
public class OrdersController : CrmControllerBase
{
    private readonly SalesOrderService _svc;
    private readonly InventoryService _stock;
    public OrdersController(CrmDbContext db, SalesOrderService svc, InventoryService stock) : base(db) { _svc = svc; _stock = stock; }

    private IQueryable<SalesOrder> Visible() => Db.SalesOrders.VisibleTo(User);

    public async Task<IActionResult> Index(string? tab, int? customerId, string? q, int page = 1)
    {
        var list = Visible();
        if (customerId.HasValue) list = list.Where(o => o.CustomerId == customerId);
        if (!string.IsNullOrWhiteSpace(q)) { var k = q.Trim(); list = list.Where(o => o.Number.Contains(k) || o.Customer!.Name.Contains(k)); }
        var today = DateTime.Today;
        ViewBag.Counts = new Dictionary<string, int>
        {
            ["open"] = await list.CountAsync(o => o.Status == SalesOrderStatus.Confirmed || o.Status == SalesOrderStatus.PartiallyDelivered),
            ["late"] = await list.CountAsync(o => (o.Status == SalesOrderStatus.Confirmed || o.Status == SalesOrderStatus.PartiallyDelivered) && o.RequestedDate < today),
            ["draft"] = await list.CountAsync(o => o.Status == SalesOrderStatus.Draft),
            ["tobill"] = await list.CountAsync(o => o.Status != SalesOrderStatus.Draft && o.Status != SalesOrderStatus.Cancelled && o.Lines.Any(l => (l.IsStockItem ? l.DeliveredQty : l.Quantity) > l.InvoicedQty)),
        };
        ViewBag.Backlog = await list.Where(o => o.Status == SalesOrderStatus.Confirmed || o.Status == SalesOrderStatus.PartiallyDelivered)
            .SelectMany(o => o.Lines).Where(l => l.IsStockItem).SumAsync(l => (decimal?)((l.Quantity - l.DeliveredQty) * l.UnitPrice)) ?? 0;
        list = (tab ?? "open") switch
        {
            "open" => list.Where(o => o.Status == SalesOrderStatus.Confirmed || o.Status == SalesOrderStatus.PartiallyDelivered),
            "late" => list.Where(o => (o.Status == SalesOrderStatus.Confirmed || o.Status == SalesOrderStatus.PartiallyDelivered) && o.RequestedDate < today),
            "draft" => list.Where(o => o.Status == SalesOrderStatus.Draft),
            "tobill" => list.Where(o => o.Status != SalesOrderStatus.Draft && o.Status != SalesOrderStatus.Cancelled && o.Lines.Any(l => (l.IsStockItem ? l.DeliveredQty : l.Quantity) > l.InvoicedQty)),
            "done" => list.Where(o => o.Status == SalesOrderStatus.Delivered || o.Status == SalesOrderStatus.Closed),
            "cancelled" => list.Where(o => o.Status == SalesOrderStatus.Cancelled),
            _ => list
        };
        const int size = 30;
        var total = await list.CountAsync();
        var rows = await list.Include(o => o.Customer).Include(o => o.Owner).Include(o => o.Lines).AsNoTracking()
            .OrderByDescending(o => o.OrderDate).ThenByDescending(o => o.Id).Skip((Math.Max(1, page) - 1) * size).Take(size).ToListAsync();
        ViewBag.Tab = tab ?? "open"; ViewBag.Q = q; ViewBag.CustomerId = customerId;
        return View(new PagedList<SalesOrder>(rows, total, Math.Max(1, page), size));
    }

    public async Task<IActionResult> Create(int? quoteId, int? contractId, int? customerId)
    {
        var vm = new SalesOrderFormViewModel { CustomerId = customerId, OwnerId = CurrentUserId };
        if (quoteId.HasValue)
        {
            var q = await Db.Quotes.Include(x => x.Lines).AsNoTracking().FirstOrDefaultAsync(x => x.Id == quoteId);
            if (q == null || !User.CanAccess(q)) return NotFound();
            if (q.Status != QuoteStatus.Accepted)
            {
                TempData["Error"] = I18n.T("Chỉ lập đơn hàng từ báo giá khách đã chấp nhận.");
                return RedirectToAction("Details", "Quotes", new { id = q.Id });
            }
            vm.QuoteId = q.Id; vm.CustomerId = q.CustomerId; vm.OpportunityId = q.OpportunityId; vm.VatPercent = Math.Round(q.VatPercent, 0);
            vm.SourceText = I18n.T("Lập từ báo giá {0}", q.Number);
            vm.Lines = SalesOrderService.LinesFromQuote(q);
            if (await Db.SalesOrders.AnyAsync(o => o.QuoteId == q.Id && o.Status != SalesOrderStatus.Cancelled))
                ViewBag.Warning = I18n.T("Báo giá này đã có đơn hàng – kiểm tra để tránh lập trùng.");
        }
        else if (contractId.HasValue)
        {
            var c = await Db.Contracts.Include(x => x.Lines).AsNoTracking().FirstOrDefaultAsync(x => x.Id == contractId);
            if (c == null || !User.CanAccess(c)) return NotFound();
            if (!c.IsSigned || c.Status is ContractStatus.Liquidated or ContractStatus.Cancelled)
            {
                TempData["Error"] = I18n.T("Chỉ lập đơn hàng từ hợp đồng đã ký và còn hiệu lực.");
                return RedirectToAction("Details", "Contracts", new { id = c.Id });
            }
            vm.ContractId = c.Id; vm.QuoteId = c.QuoteId; vm.CustomerId = c.CustomerId; vm.OpportunityId = c.OpportunityId; vm.VatPercent = Math.Round(c.VatPercent, 0);
            vm.SourceText = I18n.T("Lập từ hợp đồng {0}", c.Number);
            vm.Lines = c.Lines.OrderBy(l => l.SortOrder).Select(l => new SalesLineInput { ProductId = l.ProductId, Description = l.Description, Unit = l.Unit, Quantity = l.Quantity, UnitPrice = l.UnitPrice }).ToList();
        }
        if (vm.CustomerId.HasValue)
        {
            var cu = await Db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == vm.CustomerId);
            if (cu != null) { vm.ShippingAddress = cu.Address; vm.ReceiverPhone = cu.Phone; }
        }
        vm.WarehouseId = await Db.Warehouses.Where(w => w.IsActive).OrderBy(w => w.Id).Select(w => (int?)w.Id).FirstOrDefaultAsync();
        if (vm.Lines.Count == 0) vm.Lines.Add(new SalesLineInput());
        await LoadAsync(vm);
        return View("Form", vm);
    }

    public async Task<IActionResult> Edit(int id)
    {
        var o = await Visible().Include(x => x.Lines).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (o == null) return NotFound();
        if (!o.IsEditable) { TempData["Error"] = I18n.T("Chỉ sửa được đơn hàng nháp."); return RedirectToAction(nameof(Details), new { id }); }
        var vm = new SalesOrderFormViewModel
        {
            Id = o.Id, Number = o.Number, CustomerId = o.CustomerId, QuoteId = o.QuoteId, ContractId = o.ContractId, OpportunityId = o.OpportunityId,
            OrderDate = o.OrderDate, RequestedDate = o.RequestedDate, WarehouseId = o.WarehouseId, ShippingAddress = o.ShippingAddress, ReceiverName = o.ReceiverName,
            ReceiverPhone = o.ReceiverPhone, VatPercent = Math.Round(o.VatPercent, 0), Notes = o.Notes, OwnerId = o.OwnerId,
            Lines = o.Lines.OrderBy(l => l.SortOrder).Select(l => new SalesLineInput { ProductId = l.ProductId, Description = l.Description, Unit = l.Unit, Quantity = l.Quantity, UnitPrice = l.UnitPrice }).ToList()
        };
        if (vm.Lines.Count == 0) vm.Lines.Add(new SalesLineInput());
        await LoadAsync(vm);
        return View("Form", vm);
    }

    private async Task LoadAsync(SalesOrderFormViewModel vm)
    {
        await LoadCustomersAsync(vm.CustomerId);
        await LoadOwnersAsync(vm.OwnerId);
        ViewBag.Warehouses = new SelectList(await Db.Warehouses.Where(w => w.IsActive || w.Id == vm.WarehouseId).OrderBy(w => w.Code).Select(w => new { w.Id, Name = w.Code + " – " + w.Name }).ToListAsync(), "Id", "Name", vm.WarehouseId);
        ViewBag.ProductsJson = await ContractsController.ProductsJsonAsync(Db);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(SalesOrderFormViewModel vm, bool confirm = false)
    {
        vm.Lines = vm.Lines.Where(l => !string.IsNullOrWhiteSpace(l.Description) || l.ProductId.HasValue).ToList();
        ModelState.Clear();
        TryValidateModel(vm);
        if (vm.Lines.Count == 0) ModelState.AddModelError(string.Empty, I18n.T("Đơn hàng cần ít nhất một dòng hàng hoá / dịch vụ."));
        if (vm.CustomerId.HasValue && !await Db.Customers.VisibleTo(User, Db).AnyAsync(c => c.Id == vm.CustomerId)) ModelState.AddModelError(nameof(vm.CustomerId), I18n.T("Không tìm thấy khách hàng."));
        if (vm.RequestedDate.HasValue && vm.RequestedDate < vm.OrderDate) ModelState.AddModelError(nameof(vm.RequestedDate), I18n.T("Ngày giao yêu cầu phải từ ngày đặt hàng"));
        if (vm.WarehouseId.HasValue && !await Db.Warehouses.AnyAsync(w => w.Id == vm.WarehouseId)) vm.WarehouseId = null;
        if (!ModelState.IsValid)
        {
            if (vm.Lines.Count == 0) vm.Lines.Add(new SalesLineInput());
            await LoadAsync(vm);
            return View("Form", vm);
        }
        SalesOrder o;
        if (vm.Id == 0)
        {
            o = new SalesOrder { Number = await _svc.NextOrderNumberAsync(), CreatedAt = DateTime.Now, QuoteId = vm.QuoteId, ContractId = vm.ContractId, OpportunityId = vm.OpportunityId };
            Db.SalesOrders.Add(o);
        }
        else
        {
            o = await Visible().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == vm.Id) ?? throw new InvalidOperationException();
            if (!await CanAccessAsync(o)) return NotAllowed();
            if (!o.IsEditable) return BadRequest();
            Db.SalesOrderLines.RemoveRange(o.Lines);
            o.Lines.Clear();
        }
        o.CustomerId = vm.CustomerId; o.OrderDate = vm.OrderDate.Date; o.RequestedDate = vm.RequestedDate?.Date; o.WarehouseId = vm.WarehouseId;
        o.ShippingAddress = vm.ShippingAddress; o.ReceiverName = vm.ReceiverName; o.ReceiverPhone = vm.ReceiverPhone; o.VatPercent = vm.VatPercent; o.Notes = vm.Notes;
        o.OwnerId = vm.Id == 0 ? ResolveOwner(vm.OwnerId) : KeepOwner(o.OwnerId, vm.OwnerId);
        var sort = 1;
        foreach (var l in vm.Lines)
            o.Lines.Add(new SalesOrderLine { ProductId = l.ProductId, Description = l.Description.Trim(), Unit = l.Unit, Quantity = l.Quantity, UnitPrice = l.UnitPrice, SortOrder = sort++ });
        o.Recalculate();
        await _svc.MarkStockItemsAsync(o);
        await Db.SaveChangesAsync();
        if (confirm)
        {
            var (err, warn) = await _svc.ConfirmAsync(o);
            if (err != null) TempData["Error"] = err;
            else { TempData["Success"] = I18n.T("Đã xác nhận đơn hàng {0}.", o.Number); if (warn != null) TempData["Error"] = warn; }
        }
        else TempData["Success"] = I18n.T("Đã lưu đơn hàng {0}.", o.Number);
        return RedirectToAction(nameof(Details), new { id = o.Id });
    }

    public async Task<IActionResult> Details(int id)
    {
        var o = await Visible().Include(x => x.Customer).Include(x => x.Owner).Include(x => x.Warehouse).Include(x => x.Lines).ThenInclude(l => l.Product)
            .AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (o == null) return NotFound();
        ViewBag.Deliveries = await Db.Deliveries.Include(d => d.Warehouse).Include(d => d.Lines).AsNoTracking().Where(d => d.SalesOrderId == id).OrderByDescending(d => d.Id).ToListAsync();
        ViewBag.Invoices = await Db.Invoices.AsNoTracking().Where(i => i.SalesOrderId == id).OrderByDescending(i => i.Id).ToListAsync();
        ViewBag.Quote = o.QuoteId.HasValue ? await Db.Quotes.Where(q => q.Id == o.QuoteId).Select(q => q.Number).FirstOrDefaultAsync() : null;
        ViewBag.Contract = o.ContractId.HasValue ? await Db.Contracts.Where(c => c.Id == o.ContractId).Select(c => c.Number).FirstOrDefaultAsync() : null;
        ViewBag.Pending = await _svc.PendingAsync(id);
        var pids = o.Lines.Where(l => l.IsStockItem).Select(l => l.ProductId!.Value).Distinct().ToList();
        var on = await _stock.OnHandAsync(pids);
        ViewBag.OnHand = on;
        ViewBag.Available = await _stock.AvailableAsync(pids);
        ViewBag.Warehouses = await Db.Warehouses.Where(w => w.IsActive).OrderBy(w => w.Code).Select(w => new KeyValuePair<int, string>(w.Id, w.Code + " – " + w.Name)).ToListAsync();
        return View(o);
    }

    private async Task<SalesOrder?> LoadForUpdateAsync(int id) => await Visible().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id);

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Confirm(int id)
    {
        var o = await LoadForUpdateAsync(id);
        if (o == null) return NotFound();
        if (!await CanAccessAsync(o)) return NotAllowed();
        var (err, warn) = await _svc.ConfirmAsync(o);
        if (err != null) TempData["Error"] = err;
        else { TempData["Success"] = I18n.T("Đã xác nhận đơn hàng {0}.", o.Number); if (warn != null) TempData["Error"] = warn; }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Close(int id, string? reason)
    {
        var o = await LoadForUpdateAsync(id);
        if (o == null) return NotFound();
        if (!await CanAccessAsync(o)) return NotAllowed();
        var err = await _svc.CloseAsync(o, reason);
        if (err != null) TempData["Error"] = err; else TempData["Success"] = I18n.T("Đã đóng đơn hàng {0}.", o.Number);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id, string? reason)
    {
        var o = await LoadForUpdateAsync(id);
        if (o == null) return NotFound();
        if (!await CanAccessAsync(o)) return NotAllowed();
        var err = await _svc.CancelOrderAsync(o, reason);
        if (err != null) TempData["Error"] = err; else TempData["Success"] = I18n.T("Đã hủy đơn hàng {0}.", o.Number);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var o = await LoadForUpdateAsync(id);
        if (o == null) return NotFound();
        if (!await CanAccessAsync(o)) return NotAllowed();
        if (!o.IsEditable) { TempData["Error"] = I18n.T("Chỉ xoá được đơn hàng nháp – đơn đã xác nhận thì Hủy hoặc Đóng."); return RedirectToAction(nameof(Details), new { id }); }
        Db.SalesOrderLines.RemoveRange(o.Lines);
        Db.SalesOrders.Remove(o);
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã xoá đơn hàng {0}.", o.Number);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Lập phiếu giao cho phần chưa giao (qty[mã dòng] = số lượng); xuất kho ngay nếu chọn</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateDelivery(int id, int warehouseId, DateTime? plannedDate, string? carrier, string? notes, Dictionary<int, decimal> qty, bool ship = false)
    {
        var o = await LoadForUpdateAsync(id);
        if (o == null) return NotFound();
        if (!await CanAccessAsync(o)) return NotAllowed();
        var (d, err) = await _svc.CreateDeliveryAsync(o, warehouseId, plannedDate ?? DateTime.Today, qty, carrier, notes, CurrentUserId);
        if (err != null) { TempData["Error"] = err; return RedirectToAction(nameof(Details), new { id }); }
        if (ship && await _svc.ShipAsync(d!, CurrentUserId) is { } shipErr)
        {
            // Xuất kho không được (thiếu hàng): bỏ phiếu vừa lập để không giữ chỗ cho lần giao sau
            Db.DeliveryLines.RemoveRange(d!.Lines);
            Db.Deliveries.Remove(d);
            await Db.SaveChangesAsync();
            TempData["Error"] = shipErr;
            return RedirectToAction(nameof(Details), new { id });
        }
        TempData["Success"] = ship ? I18n.T("Đã lập và xuất kho phiếu giao {0}.", d!.Number) : I18n.T("Đã lập phiếu giao {0}.", d!.Number);
        return RedirectToAction("Details", "Deliveries", new { id = d!.Id });
    }
}

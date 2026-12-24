using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

/// <summary>Phiếu giao hàng: chờ xuất kho → đang giao (đã trừ kho) → khách đã nhận (người nhận, biên bản ký nhận)</summary>
public class DeliveriesController : CrmControllerBase
{
    private readonly SalesOrderService _svc;
    public DeliveriesController(CrmDbContext db, SalesOrderService svc) : base(db) => _svc = svc;

    /// <summary>Phiếu giao của các đơn hàng người dùng được xem</summary>
    private IQueryable<Delivery> Visible()
    {
        var orders = Db.SalesOrders.VisibleTo(User).Select(o => o.Id);
        return Db.Deliveries.Where(d => orders.Contains(d.SalesOrderId));
    }

    public async Task<IActionResult> Index(string? tab, int? warehouseId, string? q, int page = 1)
    {
        var list = Visible();
        if (warehouseId.HasValue) list = list.Where(d => d.WarehouseId == warehouseId);
        if (!string.IsNullOrWhiteSpace(q)) { var k = q.Trim(); list = list.Where(d => d.Number.Contains(k) || d.SalesOrder!.Number.Contains(k) || d.SalesOrder.Customer!.Name.Contains(k)); }
        ViewBag.Counts = await list.GroupBy(d => d.Status).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        list = (tab ?? "todo") switch
        {
            "todo" => list.Where(d => d.Status == DeliveryStatus.Draft),
            "shipping" => list.Where(d => d.Status == DeliveryStatus.Shipped),
            "done" => list.Where(d => d.Status == DeliveryStatus.Delivered),
            "cancelled" => list.Where(d => d.Status == DeliveryStatus.Cancelled),
            _ => list
        };
        const int size = 30;
        var total = await list.CountAsync();
        var rows = await list.Include(d => d.SalesOrder).ThenInclude(o => o!.Customer).Include(d => d.Warehouse).Include(d => d.Lines).AsNoTracking()
            .OrderBy(d => d.Status == DeliveryStatus.Draft || d.Status == DeliveryStatus.Shipped ? 0 : 1).ThenBy(d => d.Status == DeliveryStatus.Draft || d.Status == DeliveryStatus.Shipped ? d.PlannedDate : DateTime.MaxValue)
            .ThenByDescending(d => d.Id).Skip((Math.Max(1, page) - 1) * size).Take(size).ToListAsync();
        ViewBag.Tab = tab ?? "todo"; ViewBag.Q = q; ViewBag.WarehouseId = warehouseId;
        ViewBag.Warehouses = await Db.Warehouses.OrderBy(w => w.Code).Select(w => new KeyValuePair<int, string>(w.Id, w.Code + " – " + w.Name)).ToListAsync();
        return View(new PagedList<Delivery>(rows, total, Math.Max(1, page), size));
    }

    public async Task<IActionResult> Details(int id)
    {
        var d = await Visible().Include(x => x.Warehouse).Include(x => x.SalesOrder).ThenInclude(o => o!.Customer).Include(x => x.SalesOrder).ThenInclude(o => o!.Owner)
            .Include(x => x.Lines).ThenInclude(l => l.SalesOrderLine).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (d == null) return NotFound();
        var users = new[] { d.ShippedById, d.DeliveredById, d.CreatedById }.Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToList();
        ViewBag.Users = await Db.Users.Where(u => users.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        return View(d);
    }

    private async Task<Delivery?> LoadAsync(int id) => await Visible().FirstOrDefaultAsync(x => x.Id == id);

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Ship(int id)
    {
        var d = await LoadAsync(id);
        if (d == null) return NotFound();
        var err = await _svc.ShipAsync(d, CurrentUserId);
        if (err != null) TempData["Error"] = err; else TempData["Success"] = I18n.T("Đã xuất kho phiếu giao {0}.", d.Number);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Deliver(int id, string? receivedBy, DateTime? deliveredAt, string? note)
    {
        var d = await LoadAsync(id);
        if (d == null) return NotFound();
        if (deliveredAt > DateTime.Now) deliveredAt = DateTime.Now;
        var err = await _svc.MarkDeliveredAsync(d, receivedBy, deliveredAt, note, CurrentUserId);
        if (err != null) TempData["Error"] = err; else TempData["Success"] = I18n.T("Đã ghi nhận khách nhận hàng phiếu {0}.", d.Number);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id)
    {
        var d = await LoadAsync(id);
        if (d == null) return NotFound();
        var err = await _svc.CancelDeliveryAsync(d, CurrentUserId);
        if (err != null) TempData["Error"] = err; else TempData["Success"] = I18n.T("Đã hủy phiếu giao {0}.", d.Number);
        return RedirectToAction(nameof(Details), new { id });
    }
}

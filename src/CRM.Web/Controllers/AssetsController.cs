using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

/// <summary>Thiết bị của khách: hạn bảo hành, lịch bảo trì định kỳ, lịch sử bảo trì / sửa chữa</summary>
public class AssetsController : CrmControllerBase
{
    private readonly AssetCareService _svc;
    public AssetsController(CrmDbContext db, AssetCareService svc) : base(db) => _svc = svc;

    private IQueryable<CustomerAsset> Visible()
    {
        var ids = Db.Customers.VisibleTo(User, Db).Select(c => c.Id);
        return Db.CustomerAssets.Where(a => ids.Contains(a.CustomerId));
    }

    /// <summary>filter: due (bảo trì đến hạn 30 ngày), expiring (hết bảo hành trong 60 ngày), warranty (còn bảo hành), expired, retired</summary>
    public async Task<IActionResult> Index(string? filter, string? q, int? customerId, int page = 1)
    {
        var today = DateTime.Today;
        var all = Visible();
        ViewBag.Counts = new Dictionary<string, int>
        {
            ["due"] = await all.CountAsync(a => !a.IsRetired && a.NextMaintenanceDate != null && a.NextMaintenanceDate <= today.AddDays(30)),
            ["expiring"] = await all.CountAsync(a => !a.IsRetired && a.WarrantyEnd >= today && a.WarrantyEnd <= today.AddDays(60)),
            ["warranty"] = await all.CountAsync(a => !a.IsRetired && a.WarrantyEnd >= today),
            ["all"] = await all.CountAsync(a => !a.IsRetired)
        };
        var list = filter switch
        {
            "due" => all.Where(a => !a.IsRetired && a.NextMaintenanceDate != null && a.NextMaintenanceDate <= today.AddDays(30)),
            "expiring" => all.Where(a => !a.IsRetired && a.WarrantyEnd >= today && a.WarrantyEnd <= today.AddDays(60)),
            "warranty" => all.Where(a => !a.IsRetired && a.WarrantyEnd >= today),
            "expired" => all.Where(a => !a.IsRetired && a.WarrantyEnd < today),
            "retired" => all.Where(a => a.IsRetired),
            "covered" => all.Where(a => !a.IsRetired && a.ServiceContractId != null && Db.Contracts.Any(c => c.Id == a.ServiceContractId && c.Status == ContractStatus.Active && (c.EndDate == null || c.EndDate >= today))),
            // Hết bảo hành mà chưa có hợp đồng dịch vụ còn hiệu lực → danh sách chào bán hợp đồng dịch vụ
            "uncovered" => all.Where(a => !a.IsRetired && a.WarrantyEnd < today && !Db.Contracts.Any(c => c.Id == a.ServiceContractId && c.Status == ContractStatus.Active && (c.EndDate == null || c.EndDate >= today))),
            _ => all.Where(a => !a.IsRetired)
        };
        if (customerId.HasValue) list = list.Where(a => a.CustomerId == customerId);
        if (!string.IsNullOrWhiteSpace(q)) { q = q.Trim(); list = list.Where(a => a.Name.Contains(q) || (a.SerialNumber != null && a.SerialNumber.Contains(q)) || a.Customer!.Name.Contains(q) || a.Customer.Code.Contains(q)); }
        const int size = 30;
        var total = await list.CountAsync();
        var rows = await list.Include(a => a.Customer).AsNoTracking()
            .OrderBy(a => filter == "expiring" ? a.WarrantyEnd : a.NextMaintenanceDate ?? a.WarrantyEnd ?? DateTime.MaxValue).ThenBy(a => a.Customer!.Name)
            .Skip((Math.Max(1, page) - 1) * size).Take(size).ToListAsync();
        ViewBag.Filter = filter; ViewBag.Q = q; ViewBag.CustomerId = customerId;
        return View(new PagedList<CustomerAsset>(rows, total, Math.Max(1, page), size));
    }

    public async Task<IActionResult> Details(int id)
    {
        var a = await Visible().Include(x => x.Customer).Include(x => x.Product).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (a == null) return NotFound();
        ViewBag.Visits = await Db.AssetVisits.AsNoTracking().Where(v => v.AssetId == id).OrderByDescending(v => v.VisitDate).ThenByDescending(v => v.Id).ToListAsync();
        var users = await Db.AssetVisits.Where(v => v.AssetId == id && v.CreatedById != null).Select(v => v.CreatedById!.Value).Distinct().ToListAsync();
        ViewBag.Users = await Db.Users.AsNoTracking().Where(u => users.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        ViewBag.Coverage = await _svc.CoverageAsync(a);
        ViewBag.ServiceContract = a.ServiceContractId.HasValue ? await Db.Contracts.IgnoreQueryFilters().AsNoTracking().Where(c => c.Id == a.ServiceContractId).Select(c => new { c.Id, c.Number, c.Status, c.EndDate }).FirstOrDefaultAsync() : null;
        ViewBag.Invoice = a.InvoiceId.HasValue ? await Db.Invoices.IgnoreQueryFilters().AsNoTracking().Where(i => i.Id == a.InvoiceId).Select(i => i.Symbol + " – " + i.Number).FirstOrDefaultAsync() : null;
        return View(a);
    }

    public async Task<IActionResult> Create(int? customerId)
    {
        await LoadAsync(customerId, null);
        return View("Form", new CustomerAsset { CustomerId = customerId ?? 0 });
    }

    public async Task<IActionResult> Edit(int id)
    {
        var a = await Visible().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (a == null) return NotFound();
        await LoadAsync(a.CustomerId, a.ProductId);
        return View("Form", a);
    }

    private async Task LoadAsync(int? customerId, int? productId)
    {
        ViewBag.Customers = new SelectList(await Db.Customers.VisibleTo(User, Db).Where(c => c.AnonymizedAt == null && c.Type != CustomerType.Inactive || c.Id == customerId)
            .OrderBy(c => c.Name).Select(c => new { c.Id, Name = c.Code + " – " + c.Name }).ToListAsync(), "Id", "Name", customerId);
        ViewBag.Products = new SelectList(await Db.Products.Where(p => p.IsActive && p.Type == ProductType.Goods || p.Id == productId).OrderBy(p => p.Name)
            .Select(p => new { p.Id, Name = p.Code + " – " + p.Name }).ToListAsync(), "Id", "Name", productId);
        var cid = customerId ?? 0;
        ViewBag.Contracts = new SelectList(await Db.Contracts.Where(c => c.CustomerId == cid && (c.Status == ContractStatus.Active || c.Status == ContractStatus.Draft)).OrderByDescending(c => c.Id)
            .Select(c => new { c.Id, Name = c.Number + " – " + c.Title }).ToListAsync(), "Id", "Name");
        ViewBag.ProductTerms = await Db.Products.Where(p => p.WarrantyMonths > 0 || p.MaintenanceMonths > 0).Select(p => new { p.Id, w = p.WarrantyMonths, m = p.MaintenanceMonths }).ToListAsync();
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(CustomerAsset model)
    {
        if (!await Db.Customers.VisibleTo(User, Db).AnyAsync(c => c.Id == model.CustomerId)) ModelState.AddModelError(nameof(model.CustomerId), I18n.T("Vui lòng chọn khách hàng"));
        if (model.WarrantyEnd.HasValue && model.WarrantyEnd < model.InstalledAt) ModelState.AddModelError(nameof(model.WarrantyEnd), I18n.T("Hạn bảo hành phải sau ngày bàn giao."));
        if (!ModelState.IsValid) { await LoadAsync(model.CustomerId, model.ProductId); return View("Form", model); }
        CustomerAsset a;
        if (model.Id == 0)
        {
            a = new CustomerAsset { CreatedById = CurrentUserId, CreatedAt = DateTime.Now };
            Db.CustomerAssets.Add(a);
        }
        else
        {
            a = await Visible().FirstOrDefaultAsync(x => x.Id == model.Id) ?? throw new InvalidOperationException();
        }
        a.CustomerId = model.CustomerId; a.ProductId = model.ProductId; a.Name = model.Name.Trim(); a.SerialNumber = model.SerialNumber?.Trim(); a.Quantity = model.Quantity;
        a.Location = model.Location; a.InstalledAt = model.InstalledAt.Date; a.WarrantyEnd = model.WarrantyEnd?.Date; a.Notes = model.Notes; a.IsRetired = model.IsRetired;
        a.MaintenanceMonths = model.MaintenanceMonths is > 0 ? model.MaintenanceMonths : null;
        a.ServiceContractId = model.ServiceContractId.HasValue && await Db.Contracts.AnyAsync(c => c.Id == model.ServiceContractId && c.CustomerId == model.CustomerId) ? model.ServiceContractId : null;
        // Ngày bảo trì kế tiếp: theo ô nhập; trống mà có chu kỳ thì tính từ lần bảo trì gần nhất / ngày bàn giao
        a.NextMaintenanceDate = model.NextMaintenanceDate?.Date ?? (a.MaintenanceMonths is int m ? (a.LastMaintenanceDate ?? a.InstalledAt).AddMonths(m) : null);
        if (a.MaintenanceMonths == null && model.NextMaintenanceDate == null) a.NextMaintenanceDate = null;
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã lưu thiết bị {0}.", a.Name);
        return RedirectToAction(nameof(Details), new { id = a.Id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RecordVisit(int id, AssetVisit visit)
    {
        var a = await Visible().FirstOrDefaultAsync(x => x.Id == id);
        if (a == null) return NotFound();
        if (visit.VisitDate.Date > DateTime.Today.AddDays(1)) { TempData["Error"] = I18n.T("Ngày thực hiện không được ở tương lai."); return RedirectToAction(nameof(Details), new { id }); }
        visit.Id = 0; visit.Notes = string.IsNullOrWhiteSpace(visit.Notes) ? null : visit.Notes.Trim();
        visit.Cost = Math.Max(0, visit.Cost);
        await _svc.RecordVisitAsync(a, visit, CurrentUserId);
        TempData["Success"] = I18n.T("Đã ghi nhận {0} ngày {1}.", visit.Kind.GetDisplayName().ToLowerInvariant(), visit.VisitDate.ToString("dd/MM/yyyy"))
            + (a.NextMaintenanceDate.HasValue ? " " + I18n.T("Bảo trì kế tiếp: {0}.", a.NextMaintenanceDate.Value.ToString("dd/MM/yyyy")) : "");
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Gắn thiết bị của khách vào hợp đồng dịch vụ (từ trang hợp đồng)</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> LinkContract(int contractId, int[] assetIds)
    {
        var c = await Db.Contracts.FirstOrDefaultAsync(x => x.Id == contractId);
        if (c == null) return NotFound();
        if (!User.CanAccess(c)) return NotAllowed();
        var n = await _svc.LinkAsync(c, assetIds);
        TempData["Success"] = I18n.T("Đã gắn {0} thiết bị vào hợp đồng {1}.", n, c.Number);
        return RedirectToAction("Details", "Contracts", new { id = contractId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UnlinkContract(int id, int contractId)
    {
        var a = await Visible().FirstOrDefaultAsync(x => x.Id == id && x.ServiceContractId == contractId);
        if (a == null) return NotFound();
        a.ServiceContractId = null;
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã gỡ {0} khỏi hợp đồng.", a.Name);
        return RedirectToAction("Details", "Contracts", new { id = contractId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var a = await Visible().FirstOrDefaultAsync(x => x.Id == id);
        if (a == null) return NotFound();
        if (await Db.AssetVisits.AnyAsync(v => v.AssetId == id)) { TempData["Error"] = I18n.T("Thiết bị đã có lịch sử bảo trì – chọn \"Ngừng theo dõi\" thay vì xóa."); return RedirectToAction(nameof(Details), new { id }); }
        Db.CustomerAssets.Remove(a);
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã xóa thiết bị {0}.", a.Name);
        return RedirectToAction(nameof(Index));
    }
}

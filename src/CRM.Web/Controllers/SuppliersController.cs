using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

/// <summary>Nhà cung cấp, công nợ phải trả, phiếu chi trả nhà cung cấp</summary>
public class SuppliersController : CrmControllerBase
{
    private readonly PurchaseService _svc;
    public SuppliersController(CrmDbContext db, PurchaseService svc) : base(db) => _svc = svc;

    public async Task<IActionResult> Index(string? q, bool inactive = false)
    {
        var list = Db.Suppliers.AsNoTracking().AsQueryable();
        if (!inactive) list = list.Where(s => s.IsActive);
        if (!string.IsNullOrWhiteSpace(q)) { var k = q.Trim(); list = list.Where(s => s.Name.Contains(k) || s.Code.Contains(k) || s.TaxCode == k); }
        ViewBag.Payables = (await _svc.PayablesAsync()).ToDictionary(p => p.SupplierId);
        ViewBag.Q = q; ViewBag.Inactive = inactive;
        return View(await list.OrderBy(s => s.Name).ToListAsync());
    }

    /// <summary>Công nợ phải trả theo nhà cung cấp, quá hạn theo hạn thanh toán</summary>
    public async Task<IActionResult> Payables() => View(await _svc.PayablesAsync());

    public async Task<IActionResult> Details(int id)
    {
        var s = await Db.Suppliers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (s == null) return NotFound();
        ViewBag.Orders = await Db.PurchaseOrders.AsNoTracking().Include(p => p.Lines).Where(p => p.SupplierId == id).OrderByDescending(p => p.OrderDate).ThenByDescending(p => p.Id).Take(100).ToListAsync();
        ViewBag.Payments = await Db.SupplierPayments.AsNoTracking().Where(p => p.SupplierId == id).OrderByDescending(p => p.PaymentDate).ThenByDescending(p => p.Id).Take(100).ToListAsync();
        ViewBag.Payable = (await _svc.PayablesAsync()).FirstOrDefault(p => p.SupplierId == id);
        ViewBag.Returns = await Db.StockDocuments.AsNoTracking().Include(d => d.Lines).Where(d => d.SupplierId == id && d.Kind == StockDocKind.SupplierReturn).OrderByDescending(d => d.Id).Take(100).ToListAsync();
        return View(s);
    }

    public IActionResult Create() => View("Form", new Supplier());

    public async Task<IActionResult> Edit(int id)
    {
        var s = await Db.Suppliers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return s == null ? NotFound() : View("Form", s);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(Supplier model)
    {
        model.Code = (model.Code ?? "").Trim().ToUpperInvariant();
        if (await Db.Suppliers.AnyAsync(x => x.Code == model.Code && x.Id != model.Id)) ModelState.AddModelError(nameof(model.Code), I18n.T("Mã nhà cung cấp đã tồn tại."));
        if (!ModelState.IsValid) return View("Form", model);
        Supplier s;
        if (model.Id == 0) { s = new Supplier { CreatedAt = DateTime.Now }; Db.Suppliers.Add(s); }
        else s = await Db.Suppliers.FindAsync(model.Id) ?? throw new InvalidOperationException();
        s.Code = model.Code; s.Name = model.Name.Trim(); s.TaxCode = model.TaxCode?.Trim(); s.ContactName = model.ContactName; s.Phone = model.Phone; s.Email = model.Email;
        s.Address = model.Address; s.BankAccount = model.BankAccount; s.PaymentTermDays = model.PaymentTermDays; s.Notes = model.Notes; s.IsActive = model.IsActive;
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã lưu nhà cung cấp {0}.", s.Name);
        return RedirectToAction(nameof(Details), new { id = s.Id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var s = await Db.Suppliers.FindAsync(id);
        if (s == null) return NotFound();
        if (await Db.PurchaseOrders.AnyAsync(p => p.SupplierId == id) || await Db.SupplierPayments.AnyAsync(p => p.SupplierId == id))
        {
            TempData["Error"] = I18n.T("Nhà cung cấp đã có đơn mua / phiếu chi – bỏ chọn Đang giao dịch thay vì xoá.");
            return RedirectToAction(nameof(Details), new { id });
        }
        Db.Suppliers.Remove(s);
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã xoá nhà cung cấp {0}.", s.Name);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Ghi phiếu chi trả nhà cung cấp – chỉ quản lý (kế toán)</summary>
    [Authorize(Roles = AppRoles.ManagerGroup)]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Pay(int id, int? purchaseOrderId, decimal amount, DateTime? paymentDate, string? method, string? reference, string? notes, string? returnUrl)
    {
        var (p, err) = await _svc.PayAsync(id, purchaseOrderId, amount, paymentDate ?? DateTime.Today, method, reference, notes, CurrentUserId);
        if (err != null) TempData["Error"] = err; else TempData["Success"] = I18n.T("Đã ghi phiếu chi {0}: {1} đ.", p!.Number, p.Amount.ToMoney());
        return Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl) : RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Nhà cung cấp hoàn tiền (phiếu chi âm) – chỉ quản lý</summary>
    [Authorize(Roles = AppRoles.ManagerGroup)]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Refund(int id, decimal amount, DateTime? paymentDate, string? method, string? reference, string? notes)
    {
        var (p, err) = await _svc.SupplierRefundAsync(id, amount, paymentDate ?? DateTime.Today, method, reference, notes, CurrentUserId);
        if (err != null) TempData["Error"] = err; else TempData["Success"] = I18n.T("Đã ghi nhà cung cấp hoàn tiền {0}: {1} đ.", p!.Number, (-p.Amount).ToMoney());
        return RedirectToAction(nameof(Details), new { id });
    }

    [Authorize(Roles = AppRoles.ManagerGroup)]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeletePayment(int id, int paymentId)
    {
        var p = await Db.SupplierPayments.FirstOrDefaultAsync(x => x.Id == paymentId && x.SupplierId == id);
        if (p == null) return NotFound();
        Db.SupplierPayments.Remove(p);
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã xoá phiếu chi {0}.", p.Number);
        return RedirectToAction(nameof(Details), new { id });
    }
}

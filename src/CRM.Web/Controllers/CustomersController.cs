using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using CRM.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

public class CustomersController : CrmControllerBase
{
    public CustomersController(CrmDbContext db) : base(db) { }

    public async Task<IActionResult> Index([FromQuery] CustomerFilter f)
    {
        var q = Db.Customers.VisibleTo(User, Db).Include(c => c.Owner).AsNoTracking();
        if (!string.IsNullOrWhiteSpace(f.Keyword))
        {
            var k = f.Keyword.Trim();
            q = q.Where(c => c.Name.Contains(k) || c.Code.Contains(k) || (c.TaxCode != null && c.TaxCode.Contains(k))
                             || (c.Phone != null && c.Phone.Contains(k)) || (c.Email != null && c.Email.Contains(k)));
        }
        if (f.Type.HasValue) q = q.Where(c => c.Type == f.Type);
        if (f.Kind.HasValue) q = q.Where(c => c.Kind == f.Kind);
        if (f.Rfm.HasValue) q = q.Where(c => c.RfmSegment == f.Rfm);
        if (f.Birthday is int days and > 0)
        {
            // Sinh nhật (tháng, ngày) rơi vào N ngày tới, kể cả khi qua năm mới; 29/2 tính vào 28/2 năm không nhuận
            var keys = Enumerable.Range(0, Math.Min(days, 366)).Select(i => DateTime.Today.AddDays(i)).Select(d => d.Month * 100 + d.Day).ToList();
            if (!DateTime.IsLeapYear(DateTime.Today.Year) && keys.Contains(228)) keys.Add(229);
            q = q.Where(c => c.BirthDate != null && keys.Contains(c.BirthDate.Value.Month * 100 + c.BirthDate.Value.Day));
        }
        if (f.Health == "good") q = q.Where(c => c.HealthScore >= CustomerHealth.GoodFrom);
        else if (f.Health == "warn") q = q.Where(c => c.HealthScore >= CustomerHealth.WarnFrom && c.HealthScore < CustomerHealth.GoodFrom);
        else if (f.Health == "risk") q = q.Where(c => c.HealthScore < CustomerHealth.WarnFrom);
        if (f.OwnerId.HasValue) q = q.Where(c => c.OwnerId == f.OwnerId);

        f.Page = Math.Max(1, f.Page);
        q = q.WithTag(Db, f.TagId);
        var total = await q.CountAsync();
        var items = await q.OrderBy(c => c.Name).Skip((f.Page - 1) * f.PageSize).Take(f.PageSize).ToListAsync();

        // Doanh thu đã thắng theo khách hàng (trang hiện tại)
        var ids = items.Select(c => c.Id).ToList();
        ViewBag.Won = (await Db.Opportunities
                .Where(o => o.Stage == OpportunityStage.ClosedWon && o.CustomerId != null && ids.Contains(o.CustomerId.Value))
                .Select(o => new { o.CustomerId, o.Amount }).ToListAsync())
            .GroupBy(x => x.CustomerId!.Value).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

        await LoadOwnersAsync(f.OwnerId);
        ViewBag.Filter = f;
        await LoadRowExtrasAsync("Customer", items.Select(x => x.Id));
        return View(new PagedList<Customer>(items, total, f.Page, f.PageSize));
    }

    /// <summary>Khách hàng 360°: toàn bộ quan hệ, bán hàng, tài chính, chăm sóc của một khách hàng</summary>
    public async Task<IActionResult> Details(int id, [FromServices] Customer360Service svc, [FromServices] LoyaltyService loyalty, [FromServices] UpsellService upsell, [FromServices] PermissionService perms)
    {
        var c = await Db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (c == null) return NotFound();
        if (!await CanAccessAsync(c, edit: false)) return NotAllowed();
        ViewBag.Nps = await Db.NpsResponses.Where(r => r.CustomerId == id && r.Score != null).OrderByDescending(r => r.RespondedAt).Select(r => r.Score).FirstOrDefaultAsync();
        if (c.LoyaltyTierId != null || c.LoyaltyPoints > 0) { var ls = await loyalty.SettingsAsync(); ViewBag.Loyalty = ls; ViewBag.LoyaltyTier = ls.TierById(c.LoyaltyTierId); ViewBag.LoyaltyNext = ls.NextTier(c.LoyaltyLifetime); }
        ViewBag.LoyaltyPoints = c.LoyaltyPoints; ViewBag.LoyaltyLifetime = c.LoyaltyLifetime;
        ViewBag.Care = (await HttpContext.RequestServices.GetRequiredService<CareService>().ComputeAsync(Db.Customers.IgnoreQueryFilters().Where(x => x.Id == id))).FirstOrDefault();
        var since = DateTime.Today.AddMonths(-12);
        ViewBag.Expense12m = await Db.Expenses.Where(x => x.CustomerId == id && (x.Status == ExpenseStatus.Approved || x.Status == ExpenseStatus.Paid) && x.ExpenseDate >= since).SumAsync(x => (decimal?)x.Amount) ?? 0;
        ViewBag.Complaints = await Db.Complaints.AsNoTracking().Where(x => x.CustomerId == id).OrderByDescending(x => x.Id).Take(5).ToListAsync();
        ViewBag.Assets = await Db.CustomerAssets.AsNoTracking().Where(a => a.CustomerId == id && !a.IsRetired).OrderBy(a => a.NextMaintenanceDate ?? a.WarrantyEnd).Take(10).ToListAsync();
        ViewBag.ReferredBy = c.ReferredById.HasValue ? await Db.Customers.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == c.ReferredById).Select(x => new { x.Id, x.Name }).FirstOrDefaultAsync() : null;
        ViewBag.ReferredCustomers = await Db.Customers.IgnoreQueryFilters().AsNoTracking().Where(x => x.ReferredById == id).OrderByDescending(x => x.CreatedAt).Take(20).Select(x => new { x.Id, x.Name }).ToListAsync();
        if (c.CreditLimit.HasValue || c.CreditDays.HasValue) ViewBag.Credit = await HttpContext.RequestServices.GetRequiredService<CreditService>().CheckAsync(c.Id, 0);
        // Voucher cá nhân còn dùng được (chưa thu hồi, chưa hết hạn, chưa có lượt dùng) để nhân viên áp vào báo giá / hoá đơn
        var today = DateTime.Today;
        ViewBag.Vouchers = await Db.Vouchers.AsNoTracking().Include(v => v.Promotion)
            .Where(v => v.CustomerId == id && !v.IsRevoked && v.Promotion!.IsActive && (v.ExpiresAt == null || v.ExpiresAt >= today) && (v.Promotion.EndDate == null || v.Promotion.EndDate >= today)
                && !Db.VoucherRedemptions.Any(r => r.VoucherId == v.Id))
            .OrderBy(v => v.ExpiresAt).Take(10).ToListAsync();
        if (perms.CanController(User, "Upsell") && c.AnonymizedAt == null) ViewBag.Upsell = await upsell.SuggestAsync(new[] { id }, 30, 3);
        return View(await svc.BuildAsync(id));
    }

    public async Task<IActionResult> Create(CustomerKind kind = CustomerKind.Business)
    {
        var n = await Db.Customers.IgnoreQueryFilters().CountAsync() + 1;
        var model = new Customer { Code = $"KH{n:0000}", OwnerId = CurrentUserId, Kind = Enum.IsDefined(kind) ? kind : CustomerKind.Business };
        while (await Db.Customers.IgnoreQueryFilters().AnyAsync(c => c.Code == model.Code)) model.Code = $"KH{++n:0000}";
        await LoadOwnersAsync(model.OwnerId); await LoadPriceListsAsync(model.PriceListId); await LoadSlaPoliciesAsync(model.SlaPolicyId);
        return View("Form", model);
    }

    public async Task<IActionResult> Edit(int id)
    {
        var c = await Db.Customers.FindAsync(id);
        if (c == null) return NotFound();
        if (!await CanAccessAsync(c)) return NotAllowed();
        c.ReferrerCode = await HttpContext.RequestServices.GetRequiredService<ReferralService>().CodeOfAsync(c.ReferredById);
        await LoadOwnersAsync(c.OwnerId); await LoadPriceListsAsync(c.PriceListId); await LoadSlaPoliciesAsync(c.SlaPolicyId);
        return View("Form", c);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(Customer model)
    {
        if (await Db.Customers.IgnoreQueryFilters().AnyAsync(c => c.Code == model.Code && c.Id != model.Id))
            ModelState.AddModelError(nameof(model.Code), I18n.T("Mã khách hàng đã tồn tại"));
        // Chuẩn hoá MST (bỏ khoảng trắng / dấu chấm, đơn vị phụ thuộc dạng 0123456789-001) rồi so theo chữ số
        model.TaxCode = TaxLookupService.Normalize(model.TaxCode) ?? model.TaxCode?.Trim();
        var taxDigits = ImportService.Digits(model.TaxCode);
        if (taxDigits.Length >= 10)
        {
            var prefix = taxDigits[..10];
            var same = (await Db.Customers.IgnoreQueryFilters().Where(c => c.Id != model.Id && c.TaxCode != null && c.TaxCode.Contains(prefix))
                .Select(c => new { c.TaxCode, c.Name }).ToListAsync()).FirstOrDefault(c => ImportService.Digits(c.TaxCode) == taxDigits);
            if (same != null) ModelState.AddModelError(nameof(model.TaxCode), I18n.T("Mã số thuế đã thuộc về khách hàng khác") + $" ({same.Name})");
        }
        await NormalizeKindAsync(model);
        if (ModelState.IsValid) await DuplicateGuardAsync(nameof(Customer), model.Id, model.Name, model.TaxCode, model.Phone, model.Email);
        var (cfValues, cfErrors) = await CustomData.ReadAsync(Db, "Customer", Request.Form);
        foreach (var cfErr in cfErrors) ModelState.AddModelError(string.Empty, cfErr);
        var referrals = HttpContext.RequestServices.GetRequiredService<ReferralService>();
        var (referrerId, refErr) = await referrals.ResolveAsync(model.ReferrerCode, model.Id == 0 ? null : model.Id);
        if (refErr != null) ModelState.AddModelError(nameof(model.ReferrerCode), refErr);
        var newReferral = false;
        if (!ModelState.IsValid)
        {
            await LoadOwnersAsync(model.OwnerId); await LoadPriceListsAsync(model.PriceListId); await LoadSlaPoliciesAsync(model.SlaPolicyId);
            return View("Form", model);
        }

        if (model.Id == 0)
        {
            model.OwnerId = ResolveOwner(model.OwnerId);
            model.CreatedAt = DateTime.Now;
            model.ReferredById = referrerId; newReferral = referrerId.HasValue;
            if (!User.SeesAll()) { model.PriceListId = null; model.SlaPolicyId = null; model.CreditLimit = null; model.CreditDays = null; model.CareIntervalDays = null; }
            Db.Customers.Add(model);
        }
        else
        {
            var c = await Db.Customers.FindAsync(model.Id);
            if (c == null) return NotFound();
            if (!await CanAccessAsync(c)) return NotAllowed();
            c.Code = model.Code; c.Name = model.Name; c.Type = model.Type; c.Industry = model.Industry; c.TaxCode = model.TaxCode;
            c.Phone = model.Phone; c.Email = model.Email; c.Website = model.Website; c.Address = model.Address; c.City = model.City;
            c.EmployeeCount = model.EmployeeCount; c.Description = model.Description;
            c.Kind = model.Kind; c.Gender = model.Gender; c.BirthDate = model.BirthDate; c.IdNumber = model.IdNumber; c.OwnerId = KeepOwner(c.OwnerId, model.OwnerId);
            if (User.SeesAll()) { c.PriceListId = model.PriceListId; c.SlaPolicyId = model.SlaPolicyId; c.CreditLimit = model.CreditLimit; c.CreditDays = model.CreditDays; c.CareIntervalDays = model.CareIntervalDays is > 0 ? model.CareIntervalDays : null; }   // chỉ quản lý gắn bảng giá, SLA
            // Người giới thiệu: nhân viên ghi nhận khi chưa có; quản lý sửa / xoá được
            if (referrerId.HasValue && c.ReferredById != referrerId && (c.ReferredById == null || User.SeesAll())) { c.ReferredById = referrerId; newReferral = true; }
            else if (string.IsNullOrWhiteSpace(model.ReferrerCode) && User.SeesAll()) c.ReferredById = null;
            c.UpdatedAt = DateTime.Now;
        }
        await Db.SaveChangesAsync();
        await CustomData.SaveAsync(Db, model.Id, cfValues);
        if (newReferral && await referrals.WelcomeAsync(model.Id, CurrentUserId) is { } welcome)
        {
            await Db.SaveChangesAsync();
            TempData["Success"] = I18n.T("Đã lưu khách hàng và tặng voucher chào mừng {0}.", welcome.Code);
            return RedirectToAction(nameof(Details), new { id = model.Id });
        }
        TempData["Success"] = I18n.T("Đã lưu khách hàng.");
        return RedirectToAction(nameof(Details), new { id = model.Id });
    }

    /// <summary>Bỏ các trường không thuộc loại hình (doanh nghiệp / cá nhân); kiểm tra ngày sinh và CCCD không trùng</summary>
    private async Task NormalizeKindAsync(Customer m)
    {
        if (!Enum.IsDefined(m.Kind)) m.Kind = CustomerKind.Business;
        if (m.IsIndividual)
        {
            m.Industry = null; m.EmployeeCount = null;
            m.IdNumber = CustomerUi.NormalizeIdNumber(m.IdNumber);
            if (m.BirthDate.HasValue)
            {
                m.BirthDate = m.BirthDate.Value.Date;
                if (m.BirthDate > DateTime.Today || m.BirthDate < new DateTime(1900, 1, 1))
                    ModelState.AddModelError(nameof(m.BirthDate), I18n.T("Ngày sinh không hợp lệ"));
            }
            if (m.IdNumber != null && await Db.Customers.IgnoreQueryFilters().AnyAsync(c => c.Id != m.Id && c.IdNumber == m.IdNumber))
                ModelState.AddModelError(nameof(m.IdNumber), I18n.T("Số CCCD / hộ chiếu đã thuộc về khách hàng khác"));
        }
        else { m.Gender = null; m.BirthDate = null; m.IdNumber = null; }
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var c = await Db.Customers.FindAsync(id);
        if (c == null) return NotFound();
        if (!User.CanAccess(c)) return NotAllowed();
        var used = await Db.Contacts.AnyAsync(x => x.CustomerId == id) || await Db.Opportunities.AnyAsync(x => x.CustomerId == id)
                   || await Db.Quotes.AnyAsync(x => x.CustomerId == id) || await Db.Activities.AnyAsync(x => x.CustomerId == id) || await Db.Tickets.AnyAsync(x => x.CustomerId == id) || await Db.LoyaltyTransactions.AnyAsync(x => x.CustomerId == id)
                   || await Db.SalesOrders.IgnoreQueryFilters().AnyAsync(x => x.CustomerId == id) || await Db.Expenses.AnyAsync(x => x.CustomerId == id);
        if (used)
        {
            TempData["Error"] = I18n.T("Khách hàng đã có dữ liệu liên quan (liên hệ, cơ hội, báo giá, hoạt động). Hãy chuyển phân loại sang 'Ngừng giao dịch'.");
            return RedirectToAction(nameof(Details), new { id });
        }
        await HttpContext.RequestServices.GetRequiredService<CampaignService>().DetachAsync(customerId: c.Id);
        Db.Customers.Remove(c);
        await Db.SaveChangesAsync();
        await DeleteAttachmentsAsync(AttachmentTarget.Customer, c.Id);
        TempData["Success"] = I18n.T("Đã xóa khách hàng.");
        return RedirectToAction(nameof(Index));
    }
}

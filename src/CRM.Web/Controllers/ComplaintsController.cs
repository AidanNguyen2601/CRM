using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

/// <summary>Khiếu nại & đổi trả: tiếp nhận, phân loại, hàng trả, hoàn tiền (phiếu chi có duyệt), đổi thiết bị, bù voucher, thống kê</summary>
public class ComplaintsController : CrmControllerBase
{
    private readonly ComplaintService _svc;
    public ComplaintsController(CrmDbContext db, ComplaintService svc) : base(db) => _svc = svc;

    /// <summary>CSKH / quản lý thấy mọi khiếu nại; nhân viên khác thấy khiếu nại của khách mình phụ trách</summary>
    private IQueryable<Complaint> Visible()
    {
        if (User.IsSupportDesk() || User.SeesAll()) return Db.Complaints;
        var ids = Db.Customers.VisibleTo(User, Db).Select(c => c.Id);
        return Db.Complaints.Where(c => ids.Contains(c.CustomerId) || c.OwnerId == CurrentUserId);
    }

    private async Task<bool> CanUseCustomerAsync(int customerId) =>
        User.IsSupportDesk() || User.SeesAll() || await Db.Customers.VisibleTo(User, Db).AnyAsync(c => c.Id == customerId);

    public async Task<IActionResult> Index(ComplaintStatus? status, ComplaintCategory? category, bool overdue = false, string? q = null, int page = 1)
    {
        var today = DateTime.Today;
        var all = Visible();
        ViewBag.Counts = await all.GroupBy(c => c.Status).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        ViewBag.Overdue = await all.CountAsync(c => (c.Status == ComplaintStatus.New || c.Status == ComplaintStatus.InProgress) && c.DueDate < today);
        var since = today.AddDays(-90);
        ViewBag.ByCategory = await all.Where(c => c.CreatedAt >= since).GroupBy(c => c.Category).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        var resolved = await all.Where(c => c.ResolvedAt != null && c.CreatedAt >= since).Select(c => new { c.CreatedAt, c.ResolvedAt }).ToListAsync();
        ViewBag.AvgDays = resolved.Count == 0 ? (double?)null : resolved.Average(c => (c.ResolvedAt!.Value - c.CreatedAt).TotalDays);
        ViewBag.Refunded = await Db.Refunds.Where(r => r.Status == RefundStatus.Paid && r.PaidAt >= since && all.Select(c => c.Id).Contains(r.ComplaintId!.Value)).SumAsync(r => (decimal?)r.Amount) ?? 0;
        // Sản phẩm bị khiếu nại nhiều nhất 12 tháng: số khiếu nại / số lượng bán ra
        var year = today.AddMonths(-12);
        var byProduct = await all.Where(c => c.ProductId != null && c.CreatedAt >= year).GroupBy(c => c.ProductId!.Value).Select(g => new { g.Key, N = g.Count() })
            .OrderByDescending(x => x.N).Take(8).ToListAsync();
        var pids = byProduct.Select(x => x.Key).ToList();
        var sold = await Db.InvoiceLines.Where(l => l.ProductId != null && pids.Contains(l.ProductId.Value) && l.Invoice!.Status != InvoiceStatus.Draft && l.Invoice.Status != InvoiceStatus.Cancelled && l.Invoice.InvoiceDate >= year)
            .GroupBy(l => l.ProductId!.Value).Select(g => new { g.Key, Q = g.Sum(l => l.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Q);
        var names = await Db.Products.Where(p => pids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name);
        ViewBag.ByProduct = byProduct.Select(x => (Name: names.GetValueOrDefault(x.Key, ""), Count: x.N, Sold: sold.GetValueOrDefault(x.Key))).ToList();

        var list = all;
        if (status.HasValue) list = list.Where(c => c.Status == status);
        else if (!overdue) list = list.Where(c => c.Status == ComplaintStatus.New || c.Status == ComplaintStatus.InProgress);
        if (overdue) list = list.Where(c => (c.Status == ComplaintStatus.New || c.Status == ComplaintStatus.InProgress) && c.DueDate < today);
        if (category.HasValue) list = list.Where(c => c.Category == category);
        if (!string.IsNullOrWhiteSpace(q)) { q = q.Trim(); list = list.Where(c => c.Number.Contains(q) || c.Subject.Contains(q) || c.Customer!.Name.Contains(q)); }
        const int size = 30;
        var total = await list.CountAsync();
        var rows = await list.Include(c => c.Customer).Include(c => c.Owner).AsNoTracking().OrderBy(c => c.Status).ThenBy(c => c.DueDate).ThenByDescending(c => c.Id)
            .Skip((Math.Max(1, page) - 1) * size).Take(size).ToListAsync();
        ViewBag.Status = status; ViewBag.Category = category; ViewBag.IsOverdue = overdue; ViewBag.Q = q;
        return View(new PagedList<Complaint>(rows, total, Math.Max(1, page), size));
    }

    public async Task<IActionResult> Create(int? customerId, int? invoiceId, int? assetId)
    {
        var c = new Complaint { CustomerId = customerId ?? 0, InvoiceId = invoiceId, AssetId = assetId, OwnerId = CurrentUserId };
        if (invoiceId.HasValue && customerId == null) c.CustomerId = await Db.Invoices.Where(i => i.Id == invoiceId).Select(i => i.CustomerId ?? 0).FirstOrDefaultAsync();
        if (assetId.HasValue && c.CustomerId == 0) c.CustomerId = await Db.CustomerAssets.Where(a => a.Id == assetId).Select(a => a.CustomerId).FirstOrDefaultAsync();
        if (assetId.HasValue) { c.ProductId = await Db.CustomerAssets.Where(a => a.Id == assetId).Select(a => a.ProductId).FirstOrDefaultAsync(); c.Category = ComplaintCategory.Warranty; }
        await LoadAsync(c);
        return View("Form", c);
    }

    /// <summary>Chuyển phiếu hỗ trợ thành khiếu nại</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> FromTicket(int ticketId)
    {
        var t = await Db.Tickets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == ticketId);
        if (t == null || t.CustomerId == null) return NotFound();
        if (!await CanUseCustomerAsync(t.CustomerId.Value)) return NotAllowed();
        if (await Db.Complaints.FirstOrDefaultAsync(c => c.TicketId == ticketId) is { } existing) return RedirectToAction(nameof(Details), new { id = existing.Id });
        var c = await _svc.FromTicketAsync(t, CurrentUserId);
        Db.Complaints.Add(c);
        Db.TicketComments.Add(new TicketComment { TicketId = t.Id, Body = I18n.T("Chuyển thành khiếu nại {0}.", c.Number), IsSystem = true, IsInternal = true, CreatedAt = DateTime.Now });
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã tạo khiếu nại {0} từ phiếu {1}.", c.Number, t.Number);
        return RedirectToAction(nameof(Details), new { id = c.Id });
    }

    public async Task<IActionResult> Edit(int id)
    {
        var c = await Visible().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (c == null) return NotFound();
        await LoadAsync(c);
        return View("Form", c);
    }

    private async Task LoadAsync(Complaint c)
    {
        IQueryable<Customer> customers = User.IsSupportDesk() || User.SeesAll() ? Db.Customers : Db.Customers.VisibleTo(User, Db);
        ViewBag.Customers = new SelectList(await customers.Where(x => x.AnonymizedAt == null && x.Type != CustomerType.Inactive || x.Id == c.CustomerId).OrderBy(x => x.Name)
            .Select(x => new { x.Id, Name = x.Code + " – " + x.Name }).ToListAsync(), "Id", "Name", c.CustomerId);
        ViewBag.Owners = new SelectList(await Db.UsersInScope.Where(u => u.IsActive).OrderBy(u => u.FullName).Select(u => new { u.Id, u.FullName }).ToListAsync(), "Id", "FullName", c.OwnerId);
        var refs = await RefsAsync(c.CustomerId);
        ViewBag.Contacts = new SelectList(refs.Contacts, "Id", "Name", c.ContactId);
        ViewBag.Invoices = new SelectList(refs.Invoices, "Id", "Name", c.InvoiceId);
        ViewBag.Assets = new SelectList(refs.Assets, "Id", "Name", c.AssetId);
        ViewBag.Products = new SelectList(await Db.Products.Where(p => p.IsActive || p.Id == c.ProductId).OrderBy(p => p.Name).Select(p => new { p.Id, Name = p.Code + " – " + p.Name }).ToListAsync(), "Id", "Name", c.ProductId);
    }

    public record Ref(int Id, string Name);
    private async Task<(List<Ref> Contacts, List<Ref> Invoices, List<Ref> Assets)> RefsAsync(int customerId) => (
        await Db.Contacts.IgnoreQueryFilters().Where(x => x.CustomerId == customerId && x.AnonymizedAt == null).OrderBy(x => x.FullName).Select(x => new Ref(x.Id, x.FullName)).ToListAsync(),
        await Db.Invoices.IgnoreQueryFilters().Where(i => i.CustomerId == customerId && i.Status != InvoiceStatus.Draft && i.Status != InvoiceStatus.Cancelled)
            .OrderByDescending(i => i.InvoiceDate).Take(50).Select(i => new Ref(i.Id, i.Symbol + " – " + i.Number + " (" + i.InvoiceDate.Day + "/" + i.InvoiceDate.Month + "/" + i.InvoiceDate.Year + ")")).ToListAsync(),
        await Db.CustomerAssets.Where(a => a.CustomerId == customerId && !a.IsRetired).OrderBy(a => a.Name).Select(a => new Ref(a.Id, a.Name + (a.SerialNumber != null ? " (" + a.SerialNumber + ")" : ""))).ToListAsync());

    /// <summary>Người liên hệ / hoá đơn / thiết bị của khách (cho form)</summary>
    public async Task<IActionResult> CustomerRefs(int customerId)
    {
        if (!await CanUseCustomerAsync(customerId)) return Json(new { contacts = Array.Empty<Ref>(), invoices = Array.Empty<Ref>(), assets = Array.Empty<Ref>() });
        var (contacts, invoices, assets) = await RefsAsync(customerId);
        return Json(new { contacts, invoices, assets });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(Complaint model)
    {
        ModelState.Remove(nameof(model.Number));
        if (model.CustomerId == 0 || !await CanUseCustomerAsync(model.CustomerId)) ModelState.AddModelError(nameof(model.CustomerId), I18n.T("Vui lòng chọn khách hàng"));
        if (!ModelState.IsValid) { await LoadAsync(model); return View("Form", model); }
        Complaint c;
        if (model.Id == 0)
        {
            c = new Complaint { Number = await _svc.NextNumberAsync(), CreatedById = CurrentUserId, CreatedAt = DateTime.Now };
            Db.Complaints.Add(c);
        }
        else c = await Visible().FirstOrDefaultAsync(x => x.Id == model.Id) ?? throw new InvalidOperationException();
        var oldOwner = c.OwnerId;
        c.CustomerId = model.CustomerId; c.Subject = model.Subject.Trim(); c.Description = model.Description?.Trim(); c.Category = model.Category; c.Severity = model.Severity;
        c.DueDate = model.DueDate.Date; c.RootCause = model.RootCause?.Trim(); c.OwnerId = model.OwnerId ?? CurrentUserId;
        // Chỉ nhận liên kết thuộc đúng khách hàng
        c.ContactId = model.ContactId.HasValue && await Db.Contacts.IgnoreQueryFilters().AnyAsync(x => x.Id == model.ContactId && x.CustomerId == model.CustomerId) ? model.ContactId : null;
        var invoiceChanged = c.InvoiceId != model.InvoiceId;
        c.InvoiceId = model.InvoiceId.HasValue && await Db.Invoices.IgnoreQueryFilters().AnyAsync(x => x.Id == model.InvoiceId && x.CustomerId == model.CustomerId) ? model.InvoiceId : null;
        c.AssetId = model.AssetId.HasValue && await Db.CustomerAssets.AnyAsync(x => x.Id == model.AssetId && x.CustomerId == model.CustomerId) ? model.AssetId : null;
        c.ProductId = model.ProductId ?? (c.AssetId.HasValue ? await Db.CustomerAssets.Where(a => a.Id == c.AssetId).Select(a => a.ProductId).FirstOrDefaultAsync() : null);
        if (invoiceChanged && c.Id != 0) Db.ComplaintLines.RemoveRange(await Db.ComplaintLines.Where(l => l.ComplaintId == c.Id).ToListAsync());
        await Db.SaveChangesAsync();
        if (c.OwnerId != oldOwner && c.OwnerId != CurrentUserId)
        {
            HttpContext.RequestServices.GetRequiredService<NotificationService>().Add(c.OwnerId, "ticket", I18n.T("Bạn được giao xử lý khiếu nại {0}: {1}", c.Number, c.Subject), Url.Action(nameof(Details), new { id = c.Id }), CurrentUserId);
            await Db.SaveChangesAsync();
        }
        TempData["Success"] = I18n.T("Đã lưu khiếu nại {0}.", c.Number);
        return RedirectToAction(nameof(Details), new { id = c.Id });
    }

    public async Task<IActionResult> Details(int id)
    {
        var c = await Visible().Include(x => x.Customer).Include(x => x.Owner).Include(x => x.Lines).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (c == null) return NotFound();
        ViewBag.Contact = c.ContactId.HasValue ? await Db.Contacts.IgnoreQueryFilters().Where(x => x.Id == c.ContactId).Select(x => x.FullName).FirstOrDefaultAsync() : null;
        var inv = c.InvoiceId.HasValue ? await Db.Invoices.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == c.InvoiceId) : null;
        ViewBag.Invoice = inv;
        ViewBag.InvoiceLines = inv == null ? new List<InvoiceLine>() : await Db.InvoiceLines.AsNoTracking().Where(l => l.InvoiceId == inv.Id).OrderBy(l => l.SortOrder).ToListAsync();
        ViewBag.Asset = c.AssetId.HasValue ? await Db.CustomerAssets.AsNoTracking().FirstOrDefaultAsync(a => a.Id == c.AssetId) : null;
        ViewBag.Replacement = c.ReplacementAssetId.HasValue ? await Db.CustomerAssets.AsNoTracking().FirstOrDefaultAsync(a => a.Id == c.ReplacementAssetId) : null;
        ViewBag.Product = c.ProductId.HasValue ? await Db.Products.Where(p => p.Id == c.ProductId).Select(p => p.Code + " – " + p.Name).FirstOrDefaultAsync() : null;
        ViewBag.Ticket = c.TicketId.HasValue ? await Db.Tickets.IgnoreQueryFilters().Where(t => t.Id == c.TicketId).Select(t => t.Number).FirstOrDefaultAsync() : null;
        ViewBag.Voucher = c.VoucherId.HasValue ? await Db.Vouchers.Include(v => v.Promotion).AsNoTracking().FirstOrDefaultAsync(v => v.Id == c.VoucherId) : null;
        var refunds = await Db.Refunds.AsNoTracking().Where(r => r.ComplaintId == id).OrderBy(r => r.Id).ToListAsync();
        ViewBag.Refunds = refunds;
        var rids = refunds.Select(r => r.Id).ToList();
        ViewBag.RefundRequests = (await Db.ApprovalRequests.Include(r => r.Steps).AsNoTracking().Where(r => r.Kind == ApprovalKind.Refund && r.EntityType == nameof(Refund) && rids.Contains(r.EntityId)).ToListAsync())
            .GroupBy(r => r.EntityId).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.Id).First());
        ViewBag.Promotions = await Db.Promotions.AsNoTracking().Where(p => p.IsActive && p.StartDate <= DateTime.Today && (p.EndDate == null || p.EndDate >= DateTime.Today)).OrderBy(p => p.Name).Select(p => new { p.Id, p.Name }).ToListAsync();
        // Kho: hàng trả nhập lại kho, xuất hàng đổi
        ViewBag.Returned = await _svc.ReturnedAsync(id);
        ViewBag.StockDocs = await Db.StockDocuments.Include(d => d.Warehouse).Include(d => d.Lines).AsNoTracking().Where(d => d.ComplaintId == id).OrderBy(d => d.Id).ToListAsync();
        ViewBag.Warehouses = await Db.Warehouses.Where(w => w.IsActive).OrderBy(w => w.Code).Select(w => new KeyValuePair<int, string>(w.Id, w.Code + " – " + w.Name)).ToListAsync();
        var lineProducts = c.Lines.Where(l => l.ProductId.HasValue).Select(l => l.ProductId!.Value).ToList();
        ViewBag.GoodsLines = await Db.Products.Where(p => lineProducts.Contains(p.Id) && p.Type == ProductType.Goods).Select(p => p.Id).ToListAsync();
        ViewBag.Goods = await Db.Products.AsNoTracking().Where(p => p.IsActive && p.Type == ProductType.Goods).OrderBy(p => p.Name).Select(p => new KeyValuePair<int, string>(p.Id, p.Code + " – " + p.Name)).ToListAsync();
        return View(c);
    }

    /// <summary>Hàng trả / đổi theo dòng hoá đơn; trả về số tiền gợi ý hoàn</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetLines(int id, int[] lineId, decimal[] qty)
    {
        var c = await Visible().FirstOrDefaultAsync(x => x.Id == id);
        if (c == null) return NotFound();
        if (await Db.StockDocuments.AnyAsync(d => d.ComplaintId == id && d.Kind == StockDocKind.Return && !d.IsCancelled))
        {
            TempData["Error"] = I18n.T("Hàng trả đã nhập kho – hủy phiếu nhập hàng trả trước khi sửa danh sách hàng trả.");
            return RedirectToAction(nameof(Details), new { id });
        }
        var map = new Dictionary<int, decimal>();
        for (var i = 0; i < lineId.Length && i < qty.Length; i++) if (qty[i] > 0) map[lineId[i]] = qty[i];
        var suggest = await _svc.SetLinesAsync(c, map);
        TempData["Success"] = I18n.T("Đã lưu hàng trả / đổi. Số tiền hoàn gợi ý (gồm VAT): {0} đ.", suggest.ToMoney());
        TempData["RefundSuggest"] = suggest.ToString("0");
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Nhập lại kho hàng khách trả (qty[mã dòng hàng trả] = số lượng)</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ReceiveReturn(int id, int warehouseId, string? note, Dictionary<int, decimal> qty)
    {
        var c = await Visible().FirstOrDefaultAsync(x => x.Id == id);
        if (c == null) return NotFound();
        var (doc, err) = await _svc.ReceiveReturnAsync(c, warehouseId, qty, note, CurrentUserId);
        if (err != null) TempData["Error"] = err; else TempData["Success"] = I18n.T("Đã nhập lại kho hàng trả, phiếu {0}.", doc!.Number);
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Xuất kho hàng đổi cho khách</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> IssueReplacement(int id, int warehouseId, int productId, decimal quantity, string? note)
    {
        var c = await Visible().FirstOrDefaultAsync(x => x.Id == id);
        if (c == null) return NotFound();
        var (doc, err) = await _svc.IssueReplacementAsync(c, warehouseId, productId, quantity, note, CurrentUserId);
        if (err != null) TempData["Error"] = err; else TempData["Success"] = I18n.T("Đã xuất kho hàng đổi, phiếu {0}.", doc!.Number);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RequestRefund(int id, decimal amount, string? method, string? reason)
    {
        var c = await Visible().FirstOrDefaultAsync(x => x.Id == id);
        if (c == null) return NotFound();
        if (!c.IsOpen) { TempData["Error"] = I18n.T("Khiếu nại đã đóng."); return RedirectToAction(nameof(Details), new { id }); }
        var (r, error) = await _svc.RequestRefundAsync(c, amount, method, reason, CurrentUserId);
        if (r == null) TempData["Error"] = error;
        else TempData["Success"] = r.Status == RefundStatus.Approved ? I18n.T("Đã lập phiếu chi {0} ({1} đ) – chờ chi tiền.", r.Number, r.Amount.ToMoney()) : I18n.T("Đã lập phiếu chi {0} ({1} đ) và gửi đề nghị duyệt hoàn tiền.", r.Number, r.Amount.ToMoney());
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ResubmitRefund(int id, int refundId)
    {
        var c = await Visible().FirstOrDefaultAsync(x => x.Id == id);
        var r = await Db.Refunds.FirstOrDefaultAsync(x => x.Id == refundId && x.ComplaintId == id);
        if (c == null || r == null) return NotFound();
        var err = await _svc.ResubmitAsync(r, c, CurrentUserId);
        if (err != null) TempData["Error"] = err; else TempData["Success"] = I18n.T("Đã gửi lại đề nghị duyệt hoàn tiền.");
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelRefund(int id, int refundId)
    {
        var r = await Db.Refunds.FirstOrDefaultAsync(x => x.Id == refundId && x.ComplaintId == id && x.Status != RefundStatus.Paid);
        if (r == null || !await Visible().AnyAsync(x => x.Id == id)) return NotFound();
        r.Status = RefundStatus.Cancelled;
        foreach (var req in await Db.ApprovalRequests.Include(x => x.Steps).Where(x => x.Kind == ApprovalKind.Refund && x.EntityType == nameof(Refund) && x.EntityId == r.Id && x.Status == ApprovalStatus.Pending).ToListAsync())
        {
            req.Status = ApprovalStatus.Cancelled; req.DecidedAt = DateTime.Now;
            foreach (var s in req.Steps.Where(s => s.Status is ApprovalStepStatus.Pending or ApprovalStepStatus.Waiting)) s.Status = ApprovalStepStatus.Skipped;
        }
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã huỷ phiếu chi {0}.", r.Number);
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Ghi đã chi tiền hoàn cho khách – chỉ quản lý (kế toán)</summary>
    [Authorize(Roles = AppRoles.ManagerGroup)]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkRefundPaid(int id, int refundId, string? reference, DateTime? paidAt)
    {
        var r = await Db.Refunds.FirstOrDefaultAsync(x => x.Id == refundId && x.ComplaintId == id);
        if (r == null) return NotFound();
        var (err, points) = await _svc.MarkPaidAsync(r, reference, paidAt, CurrentUserId);
        if (err != null) TempData["Error"] = err;
        else TempData["Success"] = I18n.T("Đã ghi chi hoàn tiền {0}: {1} đ.", r.Number, r.Amount.ToMoney()) + (points > 0 ? " " + I18n.T("Thu hồi {0} điểm thưởng tương ứng.", points) : "");
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ReplaceAsset(int id, string? newSerial, bool freshWarranty)
    {
        var c = await Visible().FirstOrDefaultAsync(x => x.Id == id);
        if (c == null) return NotFound();
        var n = await _svc.ReplaceAssetAsync(c, newSerial, freshWarranty, CurrentUserId);
        if (n == null) TempData["Error"] = I18n.T("Khiếu nại chưa gắn thiết bị đang theo dõi.");
        else TempData["Success"] = I18n.T("Đã đổi thiết bị: ngừng theo dõi thiết bị cũ, tạo thiết bị mới {0}.", n.SerialNumber ?? n.Name);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Compensate(int id, int promotionId)
    {
        var c = await Visible().FirstOrDefaultAsync(x => x.Id == id);
        if (c == null) return NotFound();
        var (v, err) = await _svc.CompensateAsync(c, promotionId, CurrentUserId);
        if (v == null) TempData["Error"] = err; else TempData["Success"] = I18n.T("Đã tặng voucher {0} cho khách.", v.Code);
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Kết thúc xử lý: giải quyết / không chấp nhận / đóng / mở lại</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetStatus(int id, ComplaintStatus status, ComplaintResolution? resolution, string? note, string? rootCause)
    {
        var c = await Visible().FirstOrDefaultAsync(x => x.Id == id);
        if (c == null) return NotFound();
        if (status is ComplaintStatus.Resolved or ComplaintStatus.Rejected && string.IsNullOrWhiteSpace(note))
        { TempData["Error"] = I18n.T("Vui lòng ghi kết quả xử lý / lý do."); return RedirectToAction(nameof(Details), new { id }); }
        if (status == ComplaintStatus.Resolved && (resolution ?? c.Resolution) == ComplaintResolution.None)
        { TempData["Error"] = I18n.T("Chọn hướng xử lý trước khi đánh dấu đã giải quyết."); return RedirectToAction(nameof(Details), new { id }); }
        c.Status = status;
        if (resolution.HasValue && resolution != ComplaintResolution.None) c.Resolution = resolution.Value;
        if (!string.IsNullOrWhiteSpace(note)) c.ResolutionNote = note.Trim().Length > 2000 ? note.Trim()[..2000] : note.Trim();
        if (!string.IsNullOrWhiteSpace(rootCause)) c.RootCause = rootCause.Trim().Length > 500 ? rootCause.Trim()[..500] : rootCause.Trim();
        c.ResolvedAt = status is ComplaintStatus.Resolved or ComplaintStatus.Rejected or ComplaintStatus.Closed ? (c.ResolvedAt ?? DateTime.Now) : null;
        if (c.IsOpen) c.OverdueNotifiedAt = null;
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Khiếu nại {0}: {1}.", c.Number, status.GetDisplayName());
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Đường dẫn từ đề nghị duyệt hoàn tiền → khiếu nại</summary>
    public async Task<IActionResult> RefundOf(int id)
    {
        var cid = await Db.Refunds.Where(r => r.Id == id).Select(r => r.ComplaintId).FirstOrDefaultAsync();
        return cid.HasValue ? RedirectToAction(nameof(Details), new { id = cid }) : RedirectToAction(nameof(Index));
    }
}

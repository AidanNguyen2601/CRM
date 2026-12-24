using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Infrastructure.Reports;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace CRM.Web.Controllers;

/// <summary>Sao kê đã đọc, chờ người dùng xác nhận cột trước khi nhập</summary>
public class BankUploadSession
{
    public string Key { get; } = Guid.NewGuid().ToString("N");
    public int UserId { get; set; }
    public string FileName { get; set; } = "";
    public string? Account { get; set; }
    public List<string[]> Rows { get; set; } = new();
}

/// <summary>Đối soát ngân hàng: nhập sao kê, khớp tiền vào với hoá đơn / khách hàng, ghi phiếu thu</summary>
[Authorize(Roles = AppRoles.ManagerGroup)]
public class BankReconController : CrmControllerBase
{
    private const int MaxRows = 5000;
    private readonly BankReconService _svc;
    private readonly IMemoryCache _cache;
    public BankReconController(CrmDbContext db, BankReconService svc, IMemoryCache cache) : base(db) { _svc = svc; _cache = cache; }

    public async Task<IActionResult> Index(BankTxStatus? status, int? statementId, string? q, int page = 1)
    {
        var all = Db.BankTransactions.AsNoTracking();
        if (statementId.HasValue) all = all.Where(t => t.StatementId == statementId);
        ViewBag.Counts = await all.GroupBy(t => t.Status).Select(g => new { g.Key, N = g.Count(), A = g.Sum(t => t.Amount) }).ToDictionaryAsync(x => x.Key, x => (x.N, x.A));
        var list = all;
        // Mặc định: việc cần làm (chưa khớp + có gợi ý)
        list = status.HasValue ? list.Where(t => t.Status == status) : list.Where(t => t.Status == BankTxStatus.Suggested || t.Status == BankTxStatus.Unmatched);
        if (!string.IsNullOrWhiteSpace(q)) { q = q.Trim(); list = list.Where(t => (t.Description != null && t.Description.Contains(q)) || (t.PayerName != null && t.PayerName.Contains(q)) || (t.Reference != null && t.Reference.Contains(q))); }
        const int size = 50;
        var total = await list.CountAsync();
        var rows = await list.OrderBy(t => t.Status == BankTxStatus.Suggested ? 0 : 1).ThenByDescending(t => t.MatchScore).ThenByDescending(t => t.TxDate).ThenBy(t => t.Id)
            .Skip((Math.Max(1, page) - 1) * size).Take(size).ToListAsync();
        var invIds = rows.Where(r => r.InvoiceId.HasValue).Select(r => r.InvoiceId!.Value).Distinct().ToList();
        ViewBag.Invoices = await Db.Invoices.IgnoreQueryFilters().AsNoTracking().Where(i => invIds.Contains(i.Id))
            .Select(i => new { i.Id, i.Symbol, i.Number, i.Total, i.PaidAmount }).ToDictionaryAsync(i => i.Id, i => (Label: i.Symbol + " – " + i.Number, Outstanding: i.Total - i.PaidAmount));
        var custIds = rows.Where(r => r.CustomerId.HasValue).Select(r => r.CustomerId!.Value).Distinct().ToList();
        ViewBag.Customers = await Db.Customers.IgnoreQueryFilters().AsNoTracking().Where(c => custIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Code + " – " + c.Name);
        var payIds = rows.Where(r => r.PaymentId.HasValue).Select(r => r.PaymentId!.Value).ToList();
        ViewBag.Payments = await Db.Payments.IgnoreQueryFilters().AsNoTracking().Where(p => payIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Number);
        ViewBag.Statements = await Db.BankStatements.AsNoTracking().OrderByDescending(s => s.Id).Take(10)
            .Select(s => new StatementRow(s.Id, s.FileName, s.BankAccount, s.FromDate, s.ToDate, s.LineCount, s.DuplicateCount, s.ImportedAt,
                s.Transactions.Count(t => t.Status == BankTxStatus.Recorded), s.Transactions.Count(t => t.Status == BankTxStatus.Unmatched || t.Status == BankTxStatus.Suggested)))
            .ToListAsync();
        ViewBag.Status = status; ViewBag.StatementId = statementId; ViewBag.Q = q;
        return View(new PagedList<BankTransaction>(rows, total, Math.Max(1, page), size));
    }

    public record StatementRow(int Id, string FileName, string? Account, DateTime? From, DateTime? To, int Lines, int Duplicates, DateTime ImportedAt, int Recorded, int Pending);

    [HttpPost, ValidateAntiForgeryToken]
    [RequestSizeLimit(10_000_000)]
    public IActionResult Upload(IFormFile? file, string? account)
    {
        if (file == null || file.Length == 0) { TempData["Error"] = I18n.T("Vui lòng chọn file sao kê (.xlsx hoặc .csv)."); return RedirectToAction(nameof(Index)); }
        if (file.Length > 5_000_000) { TempData["Error"] = I18n.T("File quá lớn (tối đa 5 MB)."); return RedirectToAction(nameof(Index)); }
        List<string[]> rows;
        try
        {
            using var s = file.OpenReadStream();
            rows = XlsxReader.Read(s, file.FileName, MaxRows + 40);
        }
        catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException or IOException)
        {
            TempData["Error"] = I18n.T("Không đọc được file: {0}", ex.Message);
            return RedirectToAction(nameof(Index));
        }
        if (rows.Count > MaxRows + 30) { TempData["Error"] = I18n.T("File có quá {0} dòng – vui lòng chia nhỏ.", MaxRows); return RedirectToAction(nameof(Index)); }
        var session = new BankUploadSession { UserId = CurrentUserId, FileName = Path.GetFileName(file.FileName), Account = account, Rows = rows };
        _cache.Set("bank:" + session.Key, session, TimeSpan.FromHours(1));
        return RedirectToAction(nameof(Preview), new { key = session.Key });
    }

    private BankUploadSession? Session(string? key) =>
        key != null && _cache.TryGetValue("bank:" + key, out BankUploadSession? s) && s!.UserId == CurrentUserId ? s : null;

    /// <summary>Xem trước: cột tự nhận diện (sửa được) và các dòng tiền vào sẽ nhập</summary>
    public IActionResult Preview(string key, BankColumnMap? map)
    {
        var s = Session(key);
        if (s == null) { TempData["Error"] = I18n.T("Phiên nhập đã hết hạn – vui lòng tải file lại."); return RedirectToAction(nameof(Index)); }
        var m = map is { HeaderRow: >= 0 } ? map : BankStatementParser.Detect(s.Rows);
        var lines = BankStatementParser.Parse(s.Rows, m);
        ViewBag.Session = s; ViewBag.Map = m; ViewBag.Lines = lines;
        ViewBag.Headers = m.HeaderRow >= 0 && m.HeaderRow < s.Rows.Count ? s.Rows[m.HeaderRow] : Array.Empty<string>();
        return View();
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Import(string key, BankColumnMap map, string? account)
    {
        var s = Session(key);
        if (s == null) { TempData["Error"] = I18n.T("Phiên nhập đã hết hạn – vui lòng tải file lại."); return RedirectToAction(nameof(Index)); }
        var lines = BankStatementParser.Parse(s.Rows, map);
        if (lines.Count == 0) { TempData["Error"] = I18n.T("Không có dòng tiền vào nào đọc được – kiểm tra lại cột ngày và cột số tiền."); return RedirectToAction(nameof(Preview), new { key }); }
        var r = await _svc.ImportAsync(lines, s.FileName, account ?? s.Account, CurrentUserId);
        _cache.Remove("bank:" + key);
        TempData["Success"] = I18n.T("Đã nhập {0} khoản tiền vào ({1} dòng trùng với sao kê trước được bỏ qua); có gợi ý cho {2} khoản.", r.Statement.LineCount, r.Statement.DuplicateCount, r.Suggested);
        return RedirectToAction(nameof(Index), new { statementId = r.Statement.Id });
    }

    /// <summary>Ghi phiếu thu cho một giao dịch: theo gợi ý, hoặc theo hoá đơn / khách hàng người dùng chọn</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Record(int id, int? invoiceId, int? customerId, string? returnUrl)
    {
        var t = await Db.BankTransactions.FirstOrDefaultAsync(x => x.Id == id);
        if (t == null) return NotFound();
        if (invoiceId == null && customerId == null) { invoiceId = t.InvoiceId; customerId = t.CustomerId; }
        var (p, error) = await _svc.RecordAsync(t, invoiceId, invoiceId.HasValue ? null : customerId, CurrentUserId);
        if (p != null) TempData["Success"] = I18n.T("Đã ghi phiếu thu {0}: {1}.", p.Number, p.Amount.ToMoney());
        else TempData["Error"] = error;
        return Back(returnUrl);
    }

    /// <summary>Ghi phiếu thu hàng loạt cho các giao dịch được chọn (theo gợi ý của từng giao dịch)</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RecordSelected(int[] ids, string? returnUrl)
    {
        var txs = await Db.BankTransactions.Where(t => ids.Contains(t.Id) && t.Status == BankTxStatus.Suggested).OrderBy(t => t.TxDate).ThenBy(t => t.Id).ToListAsync();
        int ok = 0; var errors = new List<string>();
        foreach (var t in txs)
        {
            var (p, error) = await _svc.RecordAsync(t, t.InvoiceId, t.InvoiceId.HasValue ? null : t.CustomerId, CurrentUserId);
            if (p != null) ok++; else errors.Add($"{t.TxDate:dd/MM} {t.Amount.ToMoney()}: {error}");
        }
        if (ok > 0) TempData["Success"] = I18n.T("Đã ghi {0} phiếu thu từ sao kê.", ok);
        if (errors.Count > 0) TempData["Error"] = string.Join(" · ", errors.Take(5)) + (errors.Count > 5 ? " …" : "");
        if (ok == 0 && errors.Count == 0) TempData["Error"] = I18n.T("Chọn ít nhất một giao dịch có gợi ý.");
        return Back(returnUrl);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Ignore(int id, string? returnUrl)
    {
        var t = await Db.BankTransactions.FirstOrDefaultAsync(x => x.Id == id && x.Status != BankTxStatus.Recorded);
        if (t == null) return NotFound();
        t.Status = BankTxStatus.Ignored; t.ProcessedById = CurrentUserId; t.ProcessedAt = DateTime.Now;
        await Db.SaveChangesAsync();
        return Back(returnUrl);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Restore(int id, string? returnUrl)
    {
        var t = await Db.BankTransactions.FirstOrDefaultAsync(x => x.Id == id && x.Status == BankTxStatus.Ignored);
        if (t == null) return NotFound();
        t.Status = BankTxStatus.Unmatched; t.ProcessedById = null; t.ProcessedAt = null;
        await _svc.MatchAsync(new[] { t });
        await Db.SaveChangesAsync();
        return Back(returnUrl);
    }

    /// <summary>Khớp lại mọi giao dịch đang chờ (sau khi phát hành thêm hoá đơn, cập nhật mã khách...)</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Rematch(string? returnUrl)
    {
        var txs = await Db.BankTransactions.Where(t => t.Status == BankTxStatus.Unmatched || t.Status == BankTxStatus.Suggested).ToListAsync();
        var n = await _svc.MatchAsync(txs);
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã khớp lại {0} giao dịch, có gợi ý cho {1}.", txs.Count, n);
        return Back(returnUrl);
    }

    /// <summary>Xóa sao kê nhập nhầm (chỉ khi chưa có giao dịch nào được ghi phiếu thu)</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteStatement(int id)
    {
        var s = await Db.BankStatements.Include(x => x.Transactions).FirstOrDefaultAsync(x => x.Id == id);
        if (s == null) return NotFound();
        if (s.Transactions.Any(t => t.Status == BankTxStatus.Recorded)) { TempData["Error"] = I18n.T("Sao kê đã có giao dịch được ghi phiếu thu – xóa phiếu thu trước."); return RedirectToAction(nameof(Index)); }
        Db.BankTransactions.RemoveRange(s.Transactions);
        Db.BankStatements.Remove(s);
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã xóa sao kê {0}.", s.FileName);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Tìm hoá đơn còn phải thu / khách hàng để gán tay cho giao dịch</summary>
    public async Task<IActionResult> Search(string? q)
    {
        q = q?.Trim();
        if (string.IsNullOrEmpty(q) || q.Length < 2) return Json(Array.Empty<object>());
        var inv = await Db.Invoices.AsNoTracking().Where(i => (i.Status == InvoiceStatus.Issued || i.Status == InvoiceStatus.PartiallyPaid) && i.Total > i.PaidAmount
                && (i.Number.Contains(q) || i.Customer!.Name.Contains(q) || i.Customer.Code.Contains(q)))
            .OrderBy(i => i.DueDate).Take(10)
            .Select(i => new { kind = "invoice", id = i.Id, name = i.Symbol + " – " + i.Number, sub = i.Customer!.Name, amount = i.Total - i.PaidAmount }).ToListAsync();
        var cust = await Db.Customers.VisibleTo(User, Db).AsNoTracking().Where(c => c.AnonymizedAt == null && (c.Name.Contains(q) || c.Code.Contains(q) || (c.TaxCode != null && c.TaxCode.Contains(q))))
            .OrderBy(c => c.Name).Take(6).Select(c => new { kind = "customer", id = c.Id, name = c.Name, sub = c.Code, amount = 0m }).ToListAsync();
        return Json(inv.Concat(cust));
    }

    private IActionResult Back(string? returnUrl) => Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl) : RedirectToAction(nameof(Index));
}

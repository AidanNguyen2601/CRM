using System.Net;
using System.Security.Claims;
using CRM.Web.Data;
using CRM.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Infrastructure;

public record PlanRunResult(int Invoices, int Requests, int Reminders, int Overdue, int Receipts)
{
    public int Total => Invoices + Requests + Reminders + Overdue + Receipts;
}

/// <summary>Trạng thái hiển thị của một kỳ thanh toán (suy ra từ hoá đơn)</summary>
public record ItemState(string Key, string Label, string Css);

/// <summary>
/// Lịch thanh toán tự động của hợp đồng. Mỗi kỳ: đến ngày lập → lập (hoặc phát hành) hoá đơn → email đề nghị thanh toán kèm hoá đơn →
/// nhắc trước hạn → đến hạn: nhắc ghi phiếu thu hoặc tự ghi phiếu thu → quá hạn: nhắc nhân viên (và khách) → ghi nhận thu: gửi phiếu thu cho khách.
/// </summary>
public class PaymentPlanService
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private readonly CrmDbContext _db;
    private readonly NotificationService _notify;
    private readonly EmailService _mail;
    private readonly BranchDirectory _dir;
    private readonly IConfiguration _config;
    private readonly PdfService _pdf;
    private readonly DocumentDataService _docData;
    private readonly WordPdfConverter _word;
    private readonly AttachmentService _files;

    public PaymentPlanService(CrmDbContext db, NotificationService notify, EmailService mail, BranchDirectory dir, IConfiguration config,
        PdfService pdf, DocumentDataService docData, WordPdfConverter word, AttachmentService files)
    {
        _db = db; _notify = notify; _mail = mail; _dir = dir; _config = config; _pdf = pdf; _docData = docData; _word = word; _files = files;
    }

    // ================== Lập lịch ==================

    /// <summary>Số kỳ gợi ý theo thời hạn hợp đồng (tháng)</summary>
    public static int SuggestPeriods(Contract c, int cycleMonths)
    {
        if (c.StartDate == null || c.EndDate == null) return 12;
        var months = (c.EndDate.Value.Year - c.StartDate.Value.Year) * 12 + c.EndDate.Value.Month - c.StartDate.Value.Month + (c.EndDate.Value.Day >= c.StartDate.Value.Day - 1 ? 1 : 0);
        return Math.Clamp(Math.Max(1, months / Math.Max(1, cycleMonths)), 1, 120);
    }

    /// <summary>Chia đều giá trị trước thuế của hợp đồng cho các kỳ (kỳ cuối nhận phần lẻ)</summary>
    public static List<PaymentScheduleItem> BuildItems(Contract c, ContractPaymentPlan p)
    {
        var list = new List<PaymentScheduleItem>();
        var each = Math.Round(c.SubTotal / p.Periods, 0);
        for (var i = 1; i <= p.Periods; i++)
        {
            var from = p.FirstBillingDate.Date.AddMonths((i - 1) * p.CycleMonths);
            var to = from.AddMonths(p.CycleMonths).AddDays(-1);
            if (c.EndDate.HasValue && to > c.EndDate.Value.Date && c.EndDate.Value.Date >= from) to = c.EndDate.Value.Date;
            var billing = from.AddDays(-p.InvoiceLeadDays);
            list.Add(new PaymentScheduleItem
            {
                Seq = i, PeriodFrom = from, PeriodTo = to, BillingDate = billing, DueDate = billing.AddDays(p.DueDays),
                Amount = i == p.Periods ? c.SubTotal - each * (p.Periods - 1) : each, ContractId = c.Id
            });
        }
        return list;
    }

    /// <summary>Chia lại số tiền các kỳ chưa lập hoá đơn: (giá trị hợp đồng − các kỳ đã lập) / số kỳ còn lại</summary>
    public async Task<int> RedistributeAsync(ContractPaymentPlan plan, Contract c)
    {
        var items = await _db.PaymentScheduleItems.Where(i => i.PlanId == plan.Id).OrderBy(i => i.Seq).ToListAsync();
        var open = items.Where(i => i.InvoiceId == null && !i.Skipped).ToList();
        if (open.Count == 0) return 0;
        var fixedSum = items.Where(i => !open.Contains(i) && !i.Skipped).Sum(i => i.Amount);
        var remain = Math.Max(0, c.SubTotal - fixedSum);
        var each = Math.Round(remain / open.Count, 0);
        for (var k = 0; k < open.Count; k++) open[k].Amount = k == open.Count - 1 ? remain - each * (open.Count - 1) : each;
        await _db.SaveChangesAsync();
        return open.Count;
    }

    // ================== Trạng thái kỳ ==================

    public static ItemState StateOf(PaymentScheduleItem i, Invoice? inv, DateTime today)
    {
        if (i.Skipped) return new("skipped", I18n.T("Bỏ qua"), "text-bg-secondary");
        if (inv == null) return i.BillingDate.Date <= today ? new("due-bill", I18n.T("Đến ngày lập hoá đơn"), "text-bg-warning") : new("future", I18n.T("Chưa đến kỳ"), "text-bg-light border");
        return inv.Status switch
        {
            InvoiceStatus.Draft => new("draft", I18n.T("Hoá đơn nháp"), "text-bg-info"),
            InvoiceStatus.Cancelled => new("cancelled", I18n.T("Hoá đơn đã hủy"), "text-bg-secondary"),
            InvoiceStatus.Paid => new("paid", I18n.T("Đã thu"), "text-bg-success"),
            _ => inv.Outstanding > 0 && i.DueDate.Date < today ? new("overdue", I18n.T("Quá hạn"), "text-bg-danger")
                : inv.Status == InvoiceStatus.PartiallyPaid ? new("partial", I18n.T("Thu một phần"), "text-bg-primary") : new("waiting", I18n.T("Chờ thu"), "text-bg-primary")
        };
    }

    // ================== Chạy tự động ==================

    private static ClaimsPrincipal SystemUser => new(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, AppRoles.Admin), new Claim(ClaimTypes.NameIdentifier, "0") }, "plan"));

    /// <summary>Chạy lịch cho mọi hợp đồng đang hiệu lực (hoặc một hợp đồng). Gọi mỗi giờ và khi bấm "Chạy ngay".</summary>
    public async Task<PlanRunResult> RunAsync(int? contractId = null, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            int inv = 0, req = 0, rem = 0, over = 0, rec = 0;
            var today = DateTime.Today;
            var plans = await _db.ContractPaymentPlans.IgnoreQueryFilters().Include(p => p.Contract).Include(p => p.Items)
                .Where(p => p.IsActive && p.Contract!.Status == ContractStatus.Active && (contractId == null || p.ContractId == contractId)).ToListAsync(ct);
            foreach (var plan in plans)
            {
                var c = plan.Contract!;
                var smtp = await _mail.SettingsAsync();
                foreach (var item in plan.Items.Where(i => !i.Skipped).OrderBy(i => i.Seq))
                {
                    Invoice? invoice = item.InvoiceId.HasValue ? await _db.Invoices.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == item.InvoiceId, ct) : null;
                    if (item.InvoiceId.HasValue && invoice == null) { item.InvoiceId = null; await _db.SaveChangesAsync(ct); }   // hoá đơn nháp đã bị xóa → lập lại
                    if (invoice == null && item.BillingDate.Date <= today)
                    {
                        invoice = await CreateInvoiceAsync(plan, c, item, ct);
                        inv++;
                    }
                    if (invoice == null || invoice.Status is InvoiceStatus.Draft or InvoiceStatus.Cancelled) continue;
                    // Đề nghị thanh toán khi hoá đơn đã phát hành
                    if (plan.SendRequest && item.RequestSentAt == null && invoice.Outstanding > 0 && item.DueDate.Date >= today)   // kỳ đã quá hạn: gửi thông báo quá hạn thay vì đề nghị thanh toán
                        if (await SendEmailAsync(plan, c, item, invoice, "request", null, smtp, ct)) { item.RequestSentAt = DateTime.Now; req++; }
                    if (invoice.Outstanding <= 0) continue;
                    // Nhắc trước hạn
                    if (plan.RemindBeforeDays > 0 && item.ReminderSentAt == null && today >= item.DueDate.Date.AddDays(-plan.RemindBeforeDays) && today <= item.DueDate.Date)
                    {
                        await SendEmailAsync(plan, c, item, invoice, "remind", null, smtp, ct);
                        _notify.Add(c.OwnerId, "payplan", I18n.T("Sắp đến hạn thu kỳ {0}/{1} hợp đồng {2}: {3} đ (hạn {4})", item.Seq, plan.Periods, c.Number, invoice.Outstanding.ToMoney(), item.DueDate.ToDate()),
                            $"/Contracts/Details/{c.Id}", key: $"payplan-remind:{item.Id}");
                        item.ReminderSentAt = DateTime.Now; rem++;
                    }
                    // Đến hạn: tự ghi phiếu thu hoặc nhắc ghi phiếu thu
                    if (item.DueDate.Date <= today && plan.ReceiptMode == PlanReceiptMode.Auto && invoice.Status is InvoiceStatus.Issued or InvoiceStatus.PartiallyPaid)
                    {
                        var pay = await CreateAutoPaymentAsync(plan, c, item, invoice, ct);
                        await AfterPaymentAsync(pay, ct);
                        rec++;
                        continue;
                    }
                    if (item.DueDate.Date <= today && plan.ReceiptMode == PlanReceiptMode.Manual)
                        _notify.Add(c.OwnerId, "payplan", I18n.T("Đến hạn thu kỳ {0}/{1} hợp đồng {2}: {3} đ – ghi phiếu thu khi khách thanh toán", item.Seq, plan.Periods, c.Number, invoice.Outstanding.ToMoney()),
                            $"/Payments/Create?invoiceId={invoice.Id}", key: $"payplan-due:{item.Id}");
                    // Quá hạn
                    if (item.DueDate.Date < today && (item.OverdueRemindedAt == null || (DateTime.Now - item.OverdueRemindedAt.Value).TotalDays >= 7))
                    {
                        if (plan.RemindOverdue && item.OverdueRemindedAt == null) await SendEmailAsync(plan, c, item, invoice, "overdue", null, smtp, ct);
                        var days = (today - item.DueDate.Date).Days;
                        var text = I18n.T("Kỳ {0}/{1} hợp đồng {2} quá hạn {3} ngày, còn phải thu {4} đ", item.Seq, plan.Periods, c.Number, days, invoice.Outstanding.ToMoney());
                        _notify.Add(c.OwnerId, "overdue", text, $"/Invoices/Details/{invoice.Id}", key: $"payplan-over:{item.Id}:{today:yyyyMMdd}");
                        foreach (var m in await ManagersOfAsync(c.OwnerId, ct)) _notify.Add(m, "overdue", text, $"/Invoices/Details/{invoice.Id}", key: $"payplan-over:{item.Id}:{today:yyyyMMdd}:{m}");
                        item.OverdueRemindedAt = DateTime.Now; over++;
                    }
                }
                await _db.SaveChangesAsync(ct);
            }
            return new PlanRunResult(inv, req, rem, over, rec);
        }
        finally { Gate.Release(); }
    }

    private async Task<List<int>> ManagersOfAsync(int? ownerId, CancellationToken ct)
    {
        var branchId = ownerId.HasValue ? await _db.Users.AsNoTracking().Where(u => u.Id == ownerId).Select(u => (int?)u.BranchId).FirstOrDefaultAsync(ct) : null;
        var ancestors = branchId.HasValue ? _dir.Get().Ancestors(branchId.Value).ToList() : new List<int>();
        return await _db.Users.AsNoTracking().Where(u => u.IsActive && u.Role == AppRoles.Manager && ancestors.Contains(u.BranchId)).Select(u => u.Id).Take(5).ToListAsync(ct);
    }

    /// <summary>Lập hoá đơn cho kỳ (nháp hoặc phát hành theo cấu hình)</summary>
    public async Task<Invoice> CreateInvoiceAsync(ContractPaymentPlan plan, Contract c, PaymentScheduleItem item, CancellationToken ct = default)
    {
        var symbol = Symbol(c.BranchId);
        var vat = Math.Round(item.Amount * c.VatPercent / 100m, 0);
        var inv = new Invoice
        {
            Symbol = symbol, Number = await NextInvoiceNumberAsync(symbol), InvoiceDate = item.BillingDate.Date < DateTime.Today && plan.InvoiceMode == PlanInvoiceMode.Issue ? DateTime.Today : item.BillingDate.Date,
            DueDate = item.DueDate.Date, CustomerId = c.CustomerId, ContractId = c.Id, OwnerId = c.OwnerId, VatPercent = c.VatPercent, Status = InvoiceStatus.Draft,
            Notes = I18n.T("Hoá đơn kỳ {0}/{1} theo lịch thanh toán hợp đồng {2}.", item.Seq, plan.Periods, c.Number), CreatedAt = DateTime.Now
        };
        inv.Lines.Add(new InvoiceLine
        {
            Description = Cut(I18n.T("Phí kỳ {0}/{1} ({2} – {3}) – HĐ {4}", item.Seq, plan.Periods, item.PeriodFrom.ToDate(), item.PeriodTo.ToDate(), c.Number), 300),
            Unit = I18n.T("Kỳ"), Quantity = 1, UnitPrice = item.Amount, SortOrder = 1
        });
        inv.Recalculate();
        if (plan.InvoiceMode == PlanInvoiceMode.Issue) { inv.Status = InvoiceStatus.Issued; inv.IssuedAt = DateTime.Now; }
        _db.Invoices.Add(inv);
        await _db.SaveChangesAsync(ct);
        item.InvoiceId = inv.Id;
        await _db.SaveChangesAsync(ct);
        _notify.Add(c.OwnerId, "payplan", plan.InvoiceMode == PlanInvoiceMode.Issue
                ? I18n.T("Đã phát hành hoá đơn {0} kỳ {1}/{2} hợp đồng {3}", inv.FullNumber, item.Seq, plan.Periods, c.Number)
                : I18n.T("Đã lập hoá đơn nháp {0} kỳ {1}/{2} hợp đồng {3} – cần phát hành", inv.FullNumber, item.Seq, plan.Periods, c.Number),
            $"/Invoices/Details/{inv.Id}");
        return inv;
    }

    private async Task<Payment> CreateAutoPaymentAsync(ContractPaymentPlan plan, Contract c, PaymentScheduleItem item, Invoice inv, CancellationToken ct)
    {
        var prefix = $"PT-{DateTime.Today:yyyy}-";
        var n = await _db.Payments.IgnoreQueryFilters().CountAsync(x => x.Number.StartsWith(prefix), ct) + 1;
        string no;
        do no = $"{prefix}{n++:0000}"; while (await _db.Payments.IgnoreQueryFilters().AnyAsync(x => x.Number == no, ct));
        var pay = new Payment
        {
            Number = no, PaymentDate = item.DueDate.Date <= DateTime.Today ? item.DueDate.Date : DateTime.Today, CustomerId = c.CustomerId, ContractId = c.Id, InvoiceId = inv.Id, Amount = inv.Outstanding,
            Method = string.IsNullOrWhiteSpace(plan.AutoReceiptMethod) ? I18n.T("Thu tự động") : plan.AutoReceiptMethod!, Reference = I18n.T("Theo lịch thanh toán kỳ {0}/{1}", item.Seq, plan.Periods),
            Notes = I18n.T("Phiếu thu tự ghi theo lịch thanh toán hợp đồng {0}, kỳ {1}/{2}.", c.Number, item.Seq, plan.Periods), OwnerId = c.OwnerId, CreatedAt = DateTime.Now
        };
        _db.Payments.Add(pay);
        await _db.SaveChangesAsync(ct);
        _notify.Add(c.OwnerId, "payplan", I18n.T("Đã tự ghi phiếu thu {0}: {1} đ (kỳ {2}/{3} hợp đồng {4})", pay.Number, pay.Amount.ToMoney(), item.Seq, plan.Periods, c.Number), $"/Payments/Details/{pay.Id}");
        return pay;
    }

    /// <summary>Sau khi có phiếu thu (tự ghi hoặc nhân viên ghi): cập nhật hoá đơn và gửi phiếu thu cho khách nếu bật</summary>
    public async Task AfterPaymentAsync(Payment p, CancellationToken ct = default)
    {
        if (p.InvoiceId == null) return;
        var inv = await _db.Invoices.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == p.InvoiceId, ct);
        if (inv == null) return;
        inv.ApplyPayments(await _db.Payments.IgnoreQueryFilters().Where(x => x.InvoiceId == inv.Id).SumAsync(x => (decimal?)x.Amount, ct) ?? 0);
        await _db.SaveChangesAsync(ct);
        var item = await _db.PaymentScheduleItems.IgnoreQueryFilters().Include(i => i.Plan).ThenInclude(pl => pl!.Contract).FirstOrDefaultAsync(i => i.InvoiceId == inv.Id, ct);
        if (item?.Plan == null || !item.Plan.SendReceipt) return;
        if (await SendEmailAsync(item.Plan, item.Plan.Contract!, item, inv, "receipt", p, await _mail.SettingsAsync(), ct)) { item.ReceiptSentAt = DateTime.Now; await _db.SaveChangesAsync(ct); }
    }

    /// <summary>Gửi (lại) đề nghị thanh toán của một kỳ theo yêu cầu của nhân viên</summary>
    public async Task<bool> SendRequestNowAsync(PaymentScheduleItem item, CancellationToken ct = default)
    {
        var plan = await _db.ContractPaymentPlans.IgnoreQueryFilters().Include(p => p.Contract).FirstAsync(p => p.Id == item.PlanId, ct);
        var inv = item.InvoiceId.HasValue ? await _db.Invoices.IgnoreQueryFilters().FirstOrDefaultAsync(i => i.Id == item.InvoiceId, ct) : null;
        if (inv == null || inv.Status is InvoiceStatus.Draft or InvoiceStatus.Cancelled) return false;
        var ok = await SendEmailAsync(plan, plan.Contract!, item, inv, "request", null, await _mail.SettingsAsync(), ct);
        if (ok) { item.RequestSentAt = DateTime.Now; await _db.SaveChangesAsync(ct); }
        return ok;
    }

    // ================== Email ==================

    private async Task<(string Email, string Name)?> RecipientAsync(Contract c, CancellationToken ct)
    {
        var contact = c.ContactId.HasValue ? await _db.Contacts.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == c.ContactId && x.AnonymizedAt == null, ct) : null;
        if (string.IsNullOrWhiteSpace(contact?.Email))
            contact = await _db.Contacts.IgnoreQueryFilters().AsNoTracking().Where(x => x.CustomerId == c.CustomerId && x.AnonymizedAt == null && x.Email != null && x.Email != "")
                .OrderByDescending(x => x.IsPrimary).ThenBy(x => x.Id).FirstOrDefaultAsync(ct);
        if (!string.IsNullOrWhiteSpace(contact?.Email)) return (contact!.Email!, contact.FullName);
        var cust = await _db.Customers.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == c.CustomerId && x.AnonymizedAt == null, ct);
        return string.IsNullOrWhiteSpace(cust?.Email) ? null : (cust!.Email!, cust.Name);
    }

    private async Task<int> ActorAsync(Contract c, CancellationToken ct) =>
        c.OwnerId ?? await _db.Users.AsNoTracking().Where(u => u.Role == AppRoles.Admin && u.IsActive).OrderBy(u => u.Id).Select(u => u.Id).FirstAsync(ct);

    /// <summary>Hoá đơn / phiếu thu dạng file: mẫu Word mặc định (xuất PDF nếu máy chủ có LibreOffice), nếu chưa có mẫu thì dùng PDF dựng sẵn (hoá đơn)</summary>
    private async Task<(byte[] Data, string Name)?> DocumentAsync(string type, int id, CancellationToken ct)
    {
        try
        {
            var tpl = await _db.DocumentTemplates.AsNoTracking().Where(t => t.DocType == type && t.IsActive).OrderByDescending(t => t.IsDefault).ThenBy(t => t.Id).FirstOrDefaultAsync(ct);
            if (tpl != null)
            {
                var data = await _docData.BuildAsync(type, id, SystemUser);
                if (data != null)
                {
                    var docx = WordMerge.Merge(tpl.Content, data);
                    if (_word.Available) return (await _word.ConvertAsync(docx, ct), data.FileBase + ".pdf");
                    return (docx, data.FileBase + ".docx");
                }
            }
            if (type == "Invoice")
            {
                var pdf = await _pdf.RenderAsync("Invoice", id);
                if (pdf != null) return (pdf.Value.Data, pdf.Value.FileName);
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested) { }
        return null;
    }

    private async Task<bool> SendEmailAsync(ContractPaymentPlan plan, Contract c, PaymentScheduleItem item, Invoice inv, string kind, Payment? payment, SmtpSettings smtp, CancellationToken ct)
    {
        var to = await RecipientAsync(c, ct);
        var actor = await ActorAsync(c, ct);
        if (to == null)
        {
            if (kind == "request") _notify.Add(c.OwnerId, "payplan", I18n.T("Không gửi được đề nghị thanh toán kỳ {0}/{1} hợp đồng {2}: khách hàng chưa có email", item.Seq, plan.Periods, c.Number), $"/Contracts/Details/{c.Id}", key: $"payplan-noemail:{item.Id}");
            return false;
        }
        var legal = _dir.Get().LegalEntityOf(c.BranchId);
        var seller = legal?.Name ?? "";
        var owner = c.OwnerId.HasValue ? await _db.Users.AsNoTracking().Where(u => u.Id == c.OwnerId).Select(u => new { u.FullName, u.Email }).FirstOrDefaultAsync(ct) : null;
        string subject, intro, title;
        switch (kind)
        {
            case "receipt":
                title = I18n.T("Phiếu thu {0}", payment!.Number);
                subject = I18n.T("Xác nhận đã nhận thanh toán kỳ {0}/{1} – hợp đồng {2}", item.Seq, plan.Periods, c.Number);
                intro = I18n.T("{0} xác nhận đã nhận khoản thanh toán {1} đ ngày {2} cho kỳ {3}/{4} của hợp đồng {5}. Phiếu thu số {6} được đính kèm. Xin cảm ơn Quý khách.", seller, payment.Amount.ToMoney(), payment.PaymentDate.ToDate(), item.Seq, plan.Periods, c.Number, payment.Number);
                break;
            case "remind":
                title = I18n.T("Nhắc thanh toán");
                subject = I18n.T("Nhắc thanh toán kỳ {0}/{1} – hợp đồng {2} (hạn {3})", item.Seq, plan.Periods, c.Number, item.DueDate.ToDate());
                intro = I18n.T("{0} xin nhắc Quý khách khoản thanh toán kỳ {1}/{2} của hợp đồng {3} sẽ đến hạn vào ngày {4}. Nếu Quý khách đã thanh toán, vui lòng bỏ qua email này.", seller, item.Seq, plan.Periods, c.Number, item.DueDate.ToDate());
                break;
            case "overdue":
                title = I18n.T("Thông báo quá hạn thanh toán");
                subject = I18n.T("Thông báo quá hạn thanh toán kỳ {0}/{1} – hợp đồng {2}", item.Seq, plan.Periods, c.Number);
                intro = I18n.T("Khoản thanh toán kỳ {0}/{1} của hợp đồng {2} đã quá hạn từ ngày {3}. Kính đề nghị Quý khách sớm thanh toán hoặc liên hệ để được hỗ trợ. Nếu đã thanh toán, vui lòng bỏ qua email này.", item.Seq, plan.Periods, c.Number, item.DueDate.ToDate());
                break;
            default:
                title = I18n.T("Đề nghị thanh toán");
                subject = I18n.T("Đề nghị thanh toán kỳ {0}/{1} – hợp đồng {2}", item.Seq, plan.Periods, c.Number);
                intro = I18n.T("{0} trân trọng đề nghị Quý khách thanh toán kỳ {1}/{2} của hợp đồng {3}. Hoá đơn được đính kèm email này.", seller, item.Seq, plan.Periods, c.Number);
                break;
        }
        var rows = new List<(string, string)>
        {
            (I18n.T("Hợp đồng"), c.Number + " – " + c.Title), (I18n.T("Kỳ thanh toán"), $"{item.Seq}/{plan.Periods} ({item.PeriodFrom.ToDate()} – {item.PeriodTo.ToDate()})"),
            (I18n.T("Hoá đơn"), inv.FullNumber), (I18n.T("Tổng thanh toán"), inv.Total.ToMoney() + " đ")
        };
        if (kind != "receipt") { rows.Add((I18n.T("Còn phải thu"), inv.Outstanding.ToMoney() + " đ")); rows.Add((I18n.T("Hạn thanh toán"), item.DueDate.ToDate())); }
        if (!string.IsNullOrWhiteSpace(legal?.BankAccount) && kind != "receipt") rows.Add((I18n.T("Tài khoản nhận"), legal!.BankAccount!));
        var table = string.Join("", rows.Select(r => $"<tr><td style=\"padding:4px 12px 4px 0;color:#6b7280\">{WebUtility.HtmlEncode(r.Item1)}</td><td style=\"padding:4px 0;font-weight:600\">{WebUtility.HtmlEncode(r.Item2)}</td></tr>"));
        var body = $"<p>{I18n.T("Kính gửi {0},", WebUtility.HtmlEncode(to.Value.Name))}</p><p>{WebUtility.HtmlEncode(intro)}</p><table style=\"border-collapse:collapse\">{table}</table>"
            + $"<p>{I18n.T("Mọi thắc mắc xin liên hệ {0}{1}.", WebUtility.HtmlEncode(owner?.FullName ?? seller), string.IsNullOrWhiteSpace(owner?.Email) ? "" : " – " + WebUtility.HtmlEncode(owner!.Email!))}</p><p>{I18n.T("Trân trọng.")}</p>";
        var attach = new List<int>();
        var doc = kind == "receipt" ? await DocumentAsync("Payment", payment!.Id, ct) : kind == "request" ? await DocumentAsync("Invoice", inv.Id, ct) : null;
        if (doc != null)
        {
            var att = await _files.SaveBytesAsync(kind == "receipt" ? AttachmentTarget.Payment : AttachmentTarget.Invoice, kind == "receipt" ? payment!.Id : inv.Id, doc.Value.Name, doc.Value.Data,
                I18n.T("Gửi kèm email tự động theo lịch thanh toán"), actor);
            attach.Add(att.Id);
        }
        _mail.Queue(to.Value.Email, subject, EmailService.Wrap(body, smtp), "PaymentPlan", item.Id, c.CustomerId, actor, null, attach);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // ================== Hỗ trợ ==================

    private string Symbol(int branchId)
    {
        var snap = _dir.Get();
        foreach (var id in snap.Ancestors(branchId))
            if (snap.ById.TryGetValue(id, out var b) && !string.IsNullOrWhiteSpace(b.InvoiceSymbol)) return b.InvoiceSymbol!;
        return _config["Invoice:Symbol"] is { Length: > 0 } s ? s : $"1C{DateTime.Today:yy}TCR";
    }

    private async Task<string> NextInvoiceNumberAsync(string symbol)
    {
        var numbers = await _db.Invoices.IgnoreQueryFilters().Where(i => i.Symbol == symbol).Select(i => i.Number).ToListAsync();
        var max = numbers.Select(n => long.TryParse(n, out var v) ? v : 0).DefaultIfEmpty(0).Max();
        return (max + 1).ToString("00000000");
    }

    private static string Cut(string s, int max) => s.Length > max ? s[..(max - 1)] + "…" : s;
}

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CRM.Web.Data;
using CRM.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Infrastructure;

/// <summary>Một dòng tiền vào đọc từ file sao kê</summary>
public record BankLine(DateTime Date, decimal Amount, string? Description, string? Reference, string? PayerName, string? PayerAccount);

/// <summary>Vị trí các cột trong file sao kê (chỉ số cột, -1 = không có)</summary>
public class BankColumnMap
{
    public int HeaderRow { get; set; } = -1;
    public int Date { get; set; } = -1;
    /// <summary>Cột tiền vào (ghi có); nếu sao kê chỉ có một cột số tiền thì để cột đó, giá trị âm là tiền ra</summary>
    public int Credit { get; set; } = -1;
    public int Debit { get; set; } = -1;
    public int Description { get; set; } = -1;
    public int Reference { get; set; } = -1;
    public int PayerName { get; set; } = -1;
    public int PayerAccount { get; set; } = -1;
    public bool IsUsable => Date >= 0 && Credit >= 0;
}

/// <summary>Đọc file sao kê (.xlsx / .csv) của các ngân hàng: tự nhận dòng tiêu đề và cột theo tên cột thông dụng</summary>
public static class BankStatementParser
{
    private static readonly (string Field, string[] Keys)[] Hints =
    {
        ("Date", new[] { "ngay giao dich", "ngay gd", "ngay hach toan", "ngay hieu luc", "ngay", "transaction date", "posting date", "value date", "date" }),
        ("Credit", new[] { "so tien ghi co", "ghi co", "tien vao", "phat sinh co", "so tien co", "credit amount", "credit", "co" }),
        ("Debit", new[] { "so tien ghi no", "ghi no", "tien ra", "phat sinh no", "so tien no", "debit amount", "debit", "no" }),
        ("Amount", new[] { "so tien", "amount" }),
        ("Description", new[] { "noi dung giao dich", "noi dung", "dien giai", "mo ta", "chi tiet giao dich", "description", "details", "narrative", "remark" }),
        ("Reference", new[] { "so tham chieu", "ma giao dich", "so but toan", "so chung tu", "ma gd", "reference", "ref no", "transaction id", "trace" }),
        ("PayerName", new[] { "ten nguoi chuyen", "nguoi chuyen", "don vi chuyen", "ten doi ung", "ten tai khoan doi ung", "remitter", "sender", "counterparty" }),
        ("PayerAccount", new[] { "tai khoan nguoi chuyen", "so tai khoan doi ung", "tai khoan doi ung", "tk doi ung", "sender account", "counterparty account" })
    };

    /// <summary>Tìm dòng tiêu đề (trong 30 dòng đầu) có nhiều cột nhận diện được nhất và gán cột</summary>
    public static BankColumnMap Detect(List<string[]> rows)
    {
        var best = new BankColumnMap(); var bestScore = 0;
        for (var r = 0; r < Math.Min(30, rows.Count); r++)
        {
            var m = new BankColumnMap { HeaderRow = r };
            var used = new HashSet<int>(); var score = 0; var amount = -1;
            foreach (var (field, keys) in Hints)
            {
                var col = -1;
                // Khớp chính xác trước, sau đó mới khớp "chứa" (tránh "ngày" ăn mất cột "ngày hiệu lực" khi đã có "ngày giao dịch")
                foreach (var k in keys)
                {
                    for (var c = 0; c < rows[r].Length && col < 0; c++) if (!used.Contains(c) && ImportService.Norm(rows[r][c]) == k) col = c;
                    if (col >= 0) break;
                }
                if (col < 0)
                    foreach (var k in keys.Where(k => k.Length >= 4))
                    {
                        for (var c = 0; c < rows[r].Length && col < 0; c++) if (!used.Contains(c) && ImportService.Norm(rows[r][c]).Contains(k)) col = c;
                        if (col >= 0) break;
                    }
                if (col < 0) continue;
                used.Add(col); score++;
                switch (field)
                {
                    case "Date": m.Date = col; break;
                    case "Credit": m.Credit = col; break;
                    case "Debit": m.Debit = col; break;
                    case "Amount": amount = col; break;
                    case "Description": m.Description = col; break;
                    case "Reference": m.Reference = col; break;
                    case "PayerName": m.PayerName = col; break;
                    case "PayerAccount": m.PayerAccount = col; break;
                }
            }
            if (m.Credit < 0) m.Credit = amount;
            if (m.IsUsable && score > bestScore) { best = m; bestScore = score; }
        }
        return best;
    }

    /// <summary>Đọc các dòng tiền vào theo cột đã chọn; dòng không có ngày hoặc số tiền hợp lệ (dòng tổng, số dư...) bị bỏ qua</summary>
    public static List<BankLine> Parse(List<string[]> rows, BankColumnMap m)
    {
        var list = new List<BankLine>();
        if (!m.IsUsable) return list;
        string? Cell(string[] row, int c) => c >= 0 && c < row.Length && !string.IsNullOrWhiteSpace(row[c]) ? row[c].Trim() : null;
        for (var r = m.HeaderRow + 1; r < rows.Count; r++)
        {
            var row = rows[r];
            if (ParseDate(Cell(row, m.Date)) is not DateTime d) continue;
            var credit = ParseMoney(Cell(row, m.Credit));
            if (credit is null or 0) continue;
            // Một cột số tiền: âm là tiền ra. Hai cột: chỉ lấy cột ghi có
            if (credit < 0) continue;
            if (m.Debit >= 0 && m.Debit != m.Credit && ParseMoney(Cell(row, m.Debit)) is > 0 && credit == 0) continue;
            list.Add(new BankLine(d, Math.Round(credit.Value, 0), Cut(Cell(row, m.Description), 500), Cut(Cell(row, m.Reference), 100),
                Cut(Cell(row, m.PayerName), 200), Cut(Cell(row, m.PayerAccount), 50)));
        }
        return list;
    }

    private static string? Cut(string? s, int n) => s == null ? null : s.Length <= n ? s : s[..n];

    /// <summary>Số tiền kiểu Việt Nam (1.500.000 / 1,500,000 / 1500000.00 / 1.500.000,00 / "+1,500,000 VND")</summary>
    public static decimal? ParseMoney(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var neg = s.Contains('-') || (s.StartsWith('(') && s.EndsWith(')'));
        var t = Regex.Replace(s, @"[^\d.,]", "");
        if (t.Length == 0) return null;
        int dot = t.LastIndexOf('.'), comma = t.LastIndexOf(',');
        string intPart, frac = "";
        if (dot >= 0 && comma >= 0)
        {
            var sep = Math.Max(dot, comma);
            intPart = t[..sep]; frac = t[(sep + 1)..];
        }
        else if (dot >= 0 || comma >= 0)
        {
            var ch = dot >= 0 ? '.' : ',';
            var parts = t.Split(ch);
            // Nhiều dấu, hoặc phần sau dấu đúng 3 chữ số → dấu phân cách hàng nghìn
            if (parts.Length > 2 || parts[^1].Length == 3) intPart = string.Concat(parts);
            else { intPart = string.Concat(parts[..^1]); frac = parts[^1]; }
        }
        else intPart = t;
        intPart = Regex.Replace(intPart, @"[.,]", "");
        if (!decimal.TryParse(intPart + (frac.Length > 0 ? "." + frac : ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var v)) return null;
        return neg ? -v : v;
    }

    private static readonly string[] DateFormats =
    {
        "yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy", "dd.MM.yyyy", "dd/MM/yy", "yyyy/MM/dd",
        "dd/MM/yyyy HH:mm:ss", "dd/MM/yyyy HH:mm", "d/M/yyyy H:mm:ss", "d/M/yyyy H:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "dd-MM-yyyy HH:mm:ss"
    };

    public static DateTime? ParseDate(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        if (DateTime.TryParseExact(s, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d) && d.Year is > 2000 and < 2100) return d.Date;
        // Ngày kèm chữ (vd. "24/12/2026 10:15:00 SA") → lấy phần ngày đầu tiên
        var m = Regex.Match(s, @"\b(\d{1,2})[/\-.](\d{1,2})[/\-.](\d{4})\b");
        if (m.Success && DateTime.TryParseExact($"{m.Groups[1].Value.PadLeft(2, '0')}/{m.Groups[2].Value.PadLeft(2, '0')}/{m.Groups[3].Value}", "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return d;
        return null;
    }
}

/// <summary>Đánh số phiếu thu PT-yyyy-nnnn (dùng chung cho phiếu nhập tay, tự ghi theo lịch thanh toán và ghi từ sao kê)</summary>
public static class PaymentNumbers
{
    public static async Task<string> NextAsync(CrmDbContext db, CancellationToken ct = default)
    {
        var prefix = $"PT-{DateTime.Today:yyyy}-";
        var n = await db.Payments.IgnoreQueryFilters().CountAsync(x => x.Number.StartsWith(prefix), ct) + 1;
        string no;
        do no = $"{prefix}{n++:0000}"; while (await db.Payments.IgnoreQueryFilters().AnyAsync(x => x.Number == no, ct) || db.Payments.Local.Any(x => x.Number == no));
        return no;
    }
}

public record BankImportResult(BankStatement Statement, int Suggested);

/// <summary>Nhập sao kê, gợi ý hoá đơn / khách hàng cho từng khoản tiền vào và ghi phiếu thu khi người dùng xác nhận</summary>
public class BankReconService
{
    /// <summary>Gợi ý có điểm từ mức này trở lên được chọn sẵn để ghi phiếu thu hàng loạt</summary>
    public const int HighConfidence = 80;
    private const int MinSuggest = 35;

    private readonly CrmDbContext _db;
    private readonly LoyaltyService _loyalty;
    private readonly PaymentPlanService _plans;
    private readonly ILogger<BankReconService> _log;
    private readonly ReferralService _referrals;
    public BankReconService(CrmDbContext db, LoyaltyService loyalty, PaymentPlanService plans, ReferralService referrals, ILogger<BankReconService> log) { _db = db; _loyalty = loyalty; _plans = plans; _referrals = referrals; _log = log; }

    public static string Fingerprint(BankLine l)
    {
        var raw = $"{l.Date:yyyyMMdd}|{l.Amount:0}|{Fold(l.Reference)}|{Fold(l.Description)}|{Fold(l.PayerAccount)}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..64];
    }

    /// <summary>Chữ hoa không dấu, chỉ chữ / số, cách nhau một dấu cách</summary>
    public static string Fold(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var d = s.ToUpperInvariant().Replace('Đ', 'D').Replace('đ', 'D').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        }
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    private static string Compact(string? s) => Fold(s).Replace(" ", "");

    public async Task<BankImportResult> ImportAsync(IReadOnlyList<BankLine> lines, string fileName, string? account, int? userId, CancellationToken ct = default)
    {
        var st = new BankStatement { FileName = fileName.Length > 255 ? fileName[..255] : fileName, BankAccount = string.IsNullOrWhiteSpace(account) ? null : account.Trim(), ImportedById = userId, ImportedAt = DateTime.Now };
        var prints = lines.Select(Fingerprint).ToList();
        var existing = (await _db.BankTransactions.Where(t => prints.Contains(t.Fingerprint)).Select(t => t.Fingerprint).ToListAsync(ct)).ToHashSet();
        var seen = new HashSet<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            // Hai giao dịch giống hệt nhau trong cùng một file (cùng ngày, số tiền, nội dung) vẫn là hai giao dịch: thêm số thứ tự vào vân tay
            var fp = prints[i];
            if (existing.Contains(fp)) { st.DuplicateCount++; continue; }
            var k = 2; var fp0 = fp;
            while (!seen.Add(fp)) fp = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fp0 + "#" + k++)))[..64];
            var l = lines[i];
            st.Transactions.Add(new BankTransaction { TxDate = l.Date, Amount = l.Amount, Description = l.Description, Reference = l.Reference, PayerName = l.PayerName, PayerAccount = l.PayerAccount, Fingerprint = fp });
        }
        st.LineCount = st.Transactions.Count;
        st.FromDate = st.Transactions.Count > 0 ? st.Transactions.Min(t => t.TxDate) : null;
        st.ToDate = st.Transactions.Count > 0 ? st.Transactions.Max(t => t.TxDate) : null;
        _db.BankStatements.Add(st);
        var suggested = await MatchAsync(st.Transactions, ct);
        await _db.SaveChangesAsync(ct);
        return new(st, suggested);
    }

    private sealed record OpenInvoice(int Id, int? CustomerId, int? ContractId, string Symbol, string Number, decimal Outstanding, decimal Total, DateTime InvoiceDate);
    private sealed record CustomerKey(int Id, string Code, string Name, string? TaxCode);

    /// <summary>Gợi ý hoá đơn / khách hàng cho các giao dịch chưa xử lý. Trả về số giao dịch có gợi ý.</summary>
    public async Task<int> MatchAsync(IEnumerable<BankTransaction> txs, CancellationToken ct = default)
    {
        var list = txs.Where(t => t.Status is BankTxStatus.Unmatched or BankTxStatus.Suggested).ToList();
        if (list.Count == 0) return 0;
        var invoices = await _db.Invoices.IgnoreQueryFilters().AsNoTracking()
            .Where(i => (i.Status == InvoiceStatus.Issued || i.Status == InvoiceStatus.PartiallyPaid) && i.Total > i.PaidAmount)
            .Select(i => new OpenInvoice(i.Id, i.CustomerId, i.ContractId, i.Symbol, i.Number, i.Total - i.PaidAmount, i.Total, i.InvoiceDate)).ToListAsync(ct);
        var contracts = await _db.Contracts.IgnoreQueryFilters().AsNoTracking().Where(c => c.Status != ContractStatus.Draft && c.Status != ContractStatus.Cancelled)
            .Select(c => new { c.Id, c.Number, c.CustomerId }).ToListAsync(ct);
        var customers = await _db.Customers.IgnoreQueryFilters().AsNoTracking().Where(c => c.AnonymizedAt == null)
            .Select(c => new CustomerKey(c.Id, c.Code, c.Name, c.TaxCode)).ToListAsync(ct);
        // Tên "lõi" của khách để so với tên người chuyển (bỏ loại hình doanh nghiệp)
        var forms = new[] { "CONG TY", "CTY", "TNHH", "MTV", "CO PHAN", "CP", "TAP DOAN", "CHI NHANH", "CN", "DOANH NGHIEP", "DNTN", "HKD", "HO KINH DOANH", "TRUONG", "BENH VIEN" };
        string Core(string name) { var f = " " + Fold(name) + " "; foreach (var w in forms) f = f.Replace(" " + w + " ", " "); return Regex.Replace(f, @"\s+", " ").Trim(); }
        var cores = customers.Select(c => (c, core: Core(c.Name))).Where(x => x.core.Length >= 6).ToList();
        var contractByNo = contracts.Where(c => Compact(c.Number).Length >= 5).GroupBy(c => Compact(c.Number)).ToDictionary(g => g.Key, g => g.First());
        var custByCode = customers.Where(c => Compact(c.Code).Length >= 4).GroupBy(c => Compact(c.Code)).ToDictionary(g => g.Key, g => g.First());
        var custByTax = customers.Where(c => Regex.Replace(c.TaxCode ?? "", @"\D", "").Length >= 10).GroupBy(c => Regex.Replace(c.TaxCode!, @"\D", "")).ToDictionary(g => g.Key, g => g.First());
        // Hoá đơn đã được giao dịch khác (chưa ghi phiếu) gợi ý trong cùng lượt: không gợi ý trùng cho giao dịch sau
        var taken = new HashSet<int>();
        var n = 0;
        foreach (var t in list.OrderBy(t => t.TxDate).ThenBy(t => t.Id))
        {
            var text = Fold(t.Description + " " + t.Reference);
            var compact = text.Replace(" ", "");
            var tokens = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            var payer = Fold(t.PayerName);
            var scores = new Dictionary<int, (int Score, List<string> Why)>();   // theo hoá đơn
            var custScore = new Dictionary<int, (int Score, string Why)>();      // theo khách hàng
            void AddCust(int id, int s, string why) { if (!custScore.TryGetValue(id, out var o) || o.Score < s) custScore[id] = (s, why); }

            foreach (var inv in invoices)
            {
                var num = Compact(inv.Number);
                var s = 0; var why = new List<string>();
                if (num.Length >= 4 && (compact.Contains(Compact(inv.Symbol) + num) || tokens.Contains(num))) { s += 60; why.Add(I18n.T("số hoá đơn {0}", inv.Number)); }
                else
                {
                    // Số hoá đơn bỏ số 0 đầu (vd. "HD 418") – chỉ tính khi đứng sau chữ HD / HOA DON / INV
                    var bare = num.TrimStart('0');
                    if (bare.Length >= 3 && Regex.IsMatch(text, $@"\b(HD|HDON|HOA DON|HOADON|INV|INVOICE)\s?0*{bare}\b")) { s += 50; why.Add(I18n.T("số hoá đơn {0}", inv.Number)); }
                }
                if (s > 0) scores[inv.Id] = (s, why);
            }
            foreach (var (no, c) in contractByNo)
                if (compact.Contains(no))
                {
                    if (c.CustomerId is int ccid) AddCust(ccid, 45, I18n.T("số hợp đồng {0}", c.Number));
                    foreach (var inv in invoices.Where(i => i.ContractId == c.Id))
                    {
                        var cur = scores.GetValueOrDefault(inv.Id, (0, new List<string>()));
                        cur.Item2.Add(I18n.T("số hợp đồng {0}", c.Number));
                        scores[inv.Id] = (cur.Item1 + 30, cur.Item2);
                    }
                }
            foreach (var tk in tokens.Where(x => x.Length >= 4))
                if (custByCode.TryGetValue(tk, out var c)) AddCust(c.Id, 45, I18n.T("mã khách {0}", c.Code));
            foreach (Match m in Regex.Matches(compact, @"\d{10,13}"))
                if (custByTax.TryGetValue(m.Value, out var c) || (m.Value.Length > 10 && custByTax.TryGetValue(m.Value[..10], out c))) AddCust(c.Id, 45, I18n.T("mã số thuế {0}", c.TaxCode));
            foreach (var (c, core) in cores)
                if ((payer.Length > 0 && (" " + payer + " ").Contains(" " + core + " ")) || (" " + text + " ").Contains(" " + core + " ")) AddCust(c.Id, 30, I18n.T("tên {0}", c.Name));

            // Khách hàng nhận diện được → cộng điểm cho các hoá đơn của khách
            foreach (var (cid, cs) in custScore)
                foreach (var inv in invoices.Where(i => i.CustomerId == cid))
                {
                    var cur = scores.GetValueOrDefault(inv.Id, (0, new List<string>()));
                    if (!cur.Item2.Contains(cs.Why)) cur.Item2.Add(cs.Why);
                    scores[inv.Id] = (cur.Item1 + cs.Score, cur.Item2);
                }
            // Số tiền
            foreach (var inv in invoices)
            {
                var hasId = scores.TryGetValue(inv.Id, out var cur);
                if (t.Amount == inv.Outstanding) { cur.Why ??= new(); cur.Why.Add(I18n.T("đúng số còn phải thu")); cur.Score += hasId ? 40 : 0; }
                else if (t.Amount < inv.Outstanding && hasId) { cur.Why.Add(I18n.T("thanh toán một phần")); cur.Score += 5; }
                else if (t.Amount > inv.Outstanding && hasId) { cur.Score -= 40; }
                if (hasId || cur.Score > 0) scores[inv.Id] = cur;
            }
            // Không có dấu hiệu nhận diện nhưng chỉ đúng một hoá đơn có số còn phải thu bằng số tiền → gợi ý mức thấp
            var exact = invoices.Where(i => i.Outstanding == t.Amount && !taken.Contains(i.Id)).ToList();
            if (exact.Count == 1 && !scores.ContainsKey(exact[0].Id)) scores[exact[0].Id] = (MinSuggest, new List<string> { I18n.T("chỉ khớp số tiền") });

            var bestInv = scores.Where(x => !taken.Contains(x.Key) && x.Value.Score >= MinSuggest).OrderByDescending(x => x.Value.Score).ThenBy(x => invoices.First(i => i.Id == x.Key).InvoiceDate).FirstOrDefault();
            var second = scores.Where(x => x.Key != bestInv.Key && !taken.Contains(x.Key)).Select(x => x.Value.Score).DefaultIfEmpty(0).Max();
            t.InvoiceId = null; t.CustomerId = null; t.MatchScore = 0; t.MatchNote = null; t.Status = BankTxStatus.Unmatched;
            if (bestInv.Value.Why != null)
            {
                var inv = invoices.First(i => i.Id == bestInv.Key);
                var score = Math.Clamp(bestInv.Value.Score, 0, 100);
                // Hai hoá đơn điểm sát nhau → hạ độ tin cậy để người dùng tự chọn
                if (second >= score - 10 && score >= HighConfidence) score = HighConfidence - 1;
                t.InvoiceId = inv.Id; t.CustomerId = inv.CustomerId; t.MatchScore = score; t.Status = BankTxStatus.Suggested;
                t.MatchNote = Cut(string.Join(", ", bestInv.Value.Why.Distinct()));
                taken.Add(inv.Id);
                n++;
            }
            else if (custScore.Count > 0)
            {
                // Nhận ra khách nhưng không có hoá đơn phù hợp → gợi ý ghi phiếu thu không gắn hoá đơn (trả trước / cấn trừ sau)
                var bc = custScore.OrderByDescending(x => x.Value.Score).First();
                t.CustomerId = bc.Key; t.MatchScore = Math.Min(bc.Value.Score, HighConfidence - 1); t.Status = BankTxStatus.Suggested;
                t.MatchNote = Cut(bc.Value.Why + " – " + I18n.T("không có hoá đơn phù hợp"));
                n++;
            }
        }
        return n;
    }

    private static string Cut(string s) => s.Length <= 300 ? s : s[..300];

    /// <summary>
    /// Ghi phiếu thu cho một giao dịch (theo hoá đơn, hoặc chỉ theo khách hàng). Kiểm tra lại hoá đơn còn phải thu,
    /// tích điểm thưởng và chạy các bước sau thu tiền như phiếu nhập tay. Trả về lỗi nếu không ghi được.
    /// </summary>
    public async Task<(Payment? Payment, string? Error)> RecordAsync(BankTransaction t, int? invoiceId, int? customerId, int userId, CancellationToken ct = default)
    {
        if (t.Status == BankTxStatus.Recorded) return (null, I18n.T("Giao dịch đã được ghi phiếu thu."));
        Invoice? inv = null;
        if (invoiceId.HasValue)
        {
            inv = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == invoiceId, ct);
            if (inv == null) return (null, I18n.T("Hoá đơn không hợp lệ"));
            if (!inv.CanReceivePayment) return (null, I18n.T("Hoá đơn {0} không ở trạng thái chờ thanh toán.", inv.FullNumber));
            if (t.Amount > inv.Outstanding) return (null, I18n.T("Số tiền {0} vượt quá số còn phải thu của hoá đơn {1} ({2}).", t.Amount.ToMoney(), inv.FullNumber, inv.Outstanding.ToMoney()));
            customerId = inv.CustomerId;
        }
        if (customerId is not int cid || !await _db.Customers.AnyAsync(c => c.Id == cid, ct)) return (null, I18n.T("Chọn hoá đơn hoặc khách hàng cho giao dịch."));
        var p = new Payment
        {
            Number = await PaymentNumbers.NextAsync(_db, ct), PaymentDate = t.TxDate.Date, CustomerId = cid, ContractId = inv?.ContractId, InvoiceId = inv?.Id, Amount = t.Amount,
            Method = I18n.T("Chuyển khoản"), Reference = string.IsNullOrWhiteSpace(t.Reference) ? null : (t.Reference.Length > 100 ? t.Reference[..100] : t.Reference),
            Notes = string.IsNullOrWhiteSpace(t.Description) ? I18n.T("Ghi từ sao kê ngân hàng") : Cut500(I18n.T("Sao kê: {0}", t.Description)),
            OwnerId = userId, CreatedAt = DateTime.Now
        };
        _db.Payments.Add(p);
        await _db.SaveChangesAsync(ct);
        t.Status = BankTxStatus.Recorded; t.PaymentId = p.Id; t.InvoiceId = inv?.Id; t.CustomerId = cid; t.ProcessedById = userId; t.ProcessedAt = DateTime.Now;
        await _db.SaveChangesAsync(ct);
        await _loyalty.EarnForPaymentAsync(p, ct);
        await _referrals.OnPaymentAsync(p);
        try { await _plans.AfterPaymentAsync(p, ct); }   // cập nhật số đã thu của hoá đơn, gửi phiếu thu theo lịch thanh toán nếu bật
        catch (Exception ex) { _log.LogWarning(ex, "Không chạy được bước sau thu tiền cho phiếu {Number}", p.Number); }
        return (p, null);
    }

    private static string Cut500(string s) => s.Length <= 500 ? s : s[..500];

    /// <summary>Phiếu thu bị xóa → giao dịch sao kê quay lại trạng thái chờ xử lý</summary>
    public async Task ReleasePaymentAsync(int paymentId, CancellationToken ct = default)
    {
        var txs = await _db.BankTransactions.Where(t => t.PaymentId == paymentId).ToListAsync(ct);
        if (txs.Count == 0) return;
        foreach (var t in txs) { t.PaymentId = null; t.Status = BankTxStatus.Unmatched; t.ProcessedAt = null; t.ProcessedById = null; }
        await MatchAsync(txs, ct);
        await _db.SaveChangesAsync(ct);
    }
}

/// <summary>Nội dung chuyển khoản gợi ý cho khách: mã khách + số hoá đơn (để đối soát sao kê tự khớp)</summary>
public static class InvoiceUi
{
    public static string TransferNote(Invoice inv) =>
        BankReconService.Fold($"{inv.Customer?.Code} TT HD {inv.Number}");
}

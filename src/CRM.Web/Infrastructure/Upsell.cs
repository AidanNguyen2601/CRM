using CRM.Web.Data;
using CRM.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace CRM.Web.Infrastructure;

/// <summary>Một gợi ý bán thêm / bán chéo cho khách hàng</summary>
public class UpsellSuggestion
{
    public int CustomerId { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public string? ProductCode { get; set; }
    /// <summary>Điểm phù hợp 0–100</summary>
    public int Score { get; set; }
    public decimal EstimatedValue { get; set; }
    public List<string> Reasons { get; } = new();
}

/// <summary>Khách hàng quá chu kỳ mua lại thường lệ</summary>
public class RepurchaseSuggestion
{
    public int CustomerId { get; set; }
    public int Purchases { get; set; }
    public int AvgIntervalDays { get; set; }
    public int DaysSinceLast { get; set; }
    public DateTime LastPurchase { get; set; }
    public decimal AvgOrderValue { get; set; }
}

/// <summary>
/// Gợi ý bán thêm dựa trên lịch sử mua (dòng hợp đồng đã ký + dòng hoá đơn đã phát hành):
/// (1) sản phẩm thường được mua cùng (khách mua A thì x% cũng mua B, lift > 1),
/// (2) mức phổ biến trong khách cùng ngành, (3) khách quá chu kỳ mua lại.
/// </summary>
public class UpsellService
{
    private const string CacheKey = "upsell.model";
    private const int SuppressDays = 180;
    private readonly CrmDbContext _db;
    private readonly IMemoryCache _cache;
    public UpsellService(CrmDbContext db, IMemoryCache cache) { _db = db; _cache = cache; }

    private class Model
    {
        public Dictionary<int, HashSet<int>> Owned { get; } = new();          // khách → sản phẩm đã mua
        public Dictionary<int, string?> Industry { get; } = new();
        public Dictionary<int, (string Name, string Code)> Products { get; } = new();
        public Dictionary<int, decimal> AvgValue { get; } = new();            // giá trị mua trung bình / khách của sản phẩm
        public Dictionary<(int A, int B), int> Pair { get; } = new();          // số khách mua cả A và B
        public Dictionary<int, int> Count { get; } = new();                    // số khách mua sản phẩm
        public Dictionary<(string Industry, int P), int> IndustryCount { get; } = new();
        public Dictionary<string, int> IndustrySize { get; } = new();
        public Dictionary<int, List<(DateTime Date, decimal Total)>> Purchases { get; } = new();
        public int Buyers { get; set; }
    }

    public static void Invalidate(IMemoryCache cache) => cache.Remove(CacheKey);

    private async Task<Model> ModelAsync()
    {
        if (_cache.TryGetValue(CacheKey, out Model? cached) && cached != null) return cached;
        var m = new Model();
        var contractLines = await _db.Set<ContractLine>().AsNoTracking()
            .Where(l => l.ProductId != null && l.Contract!.CustomerId != null && l.Contract.Status != ContractStatus.Draft && l.Contract.Status != ContractStatus.Cancelled)
            .Select(l => new { C = l.Contract!.CustomerId!.Value, P = l.ProductId!.Value, l.LineTotal }).ToListAsync();
        var invoiceLines = await _db.Set<InvoiceLine>().AsNoTracking()
            .Where(l => l.ProductId != null && l.Invoice!.CustomerId != null && l.Invoice.ContractId == null
                && (l.Invoice.Status == InvoiceStatus.Issued || l.Invoice.Status == InvoiceStatus.PartiallyPaid || l.Invoice.Status == InvoiceStatus.Paid))
            .Select(l => new { C = l.Invoice!.CustomerId!.Value, P = l.ProductId!.Value, l.LineTotal }).ToListAsync();
        var lines = contractLines.Concat(invoiceLines).ToList();
        foreach (var g in lines.GroupBy(l => l.C)) m.Owned[g.Key] = g.Select(l => l.P).ToHashSet();
        foreach (var g in lines.GroupBy(l => l.P))
        {
            m.Count[g.Key] = g.Select(l => l.C).Distinct().Count();
            m.AvgValue[g.Key] = Math.Round(g.GroupBy(l => l.C).Average(x => x.Sum(l => l.LineTotal)), 0);
        }
        foreach (var set in m.Owned.Values)
        {
            var arr = set.ToArray();
            for (var i = 0; i < arr.Length; i++)
                for (var j = 0; j < arr.Length; j++)
                    if (i != j) m.Pair[(arr[i], arr[j])] = m.Pair.GetValueOrDefault((arr[i], arr[j])) + 1;
        }
        m.Buyers = m.Owned.Count;
        foreach (var c in await _db.Customers.IgnoreQueryFilters().AsNoTracking().Select(c => new { c.Id, c.Industry }).ToListAsync()) m.Industry[c.Id] = c.Industry;
        foreach (var (cid, set) in m.Owned)
        {
            var ind = m.Industry.GetValueOrDefault(cid);
            if (string.IsNullOrWhiteSpace(ind)) continue;
            m.IndustrySize[ind] = m.IndustrySize.GetValueOrDefault(ind) + 1;
            foreach (var p in set) m.IndustryCount[(ind, p)] = m.IndustryCount.GetValueOrDefault((ind, p)) + 1;
        }
        foreach (var p in await _db.Products.AsNoTracking().Select(p => new { p.Id, p.Name, p.Code }).ToListAsync()) m.Products[p.Id] = (p.Name, p.Code);
        var invoices = await _db.Invoices.IgnoreQueryFilters().AsNoTracking()
            .Where(i => i.CustomerId != null && (i.Status == InvoiceStatus.Issued || i.Status == InvoiceStatus.PartiallyPaid || i.Status == InvoiceStatus.Paid))
            .Select(i => new { C = i.CustomerId!.Value, i.InvoiceDate, i.Total }).ToListAsync();
        foreach (var g in invoices.GroupBy(i => i.C)) m.Purchases[g.Key] = g.OrderBy(i => i.InvoiceDate).Select(i => (i.InvoiceDate.Date, i.Total)).ToList();
        _cache.Set(CacheKey, m, TimeSpan.FromMinutes(15));
        return m;
    }

    /// <summary>Gợi ý sản phẩm cho các khách hàng (chưa mua, chưa bị bỏ qua / đã tạo cơ hội trong 180 ngày)</summary>
    public async Task<List<UpsellSuggestion>> SuggestAsync(IReadOnlyCollection<int> customerIds, int minScore = 20, int perCustomer = 5)
    {
        var m = await ModelAsync();
        var suppressed = (await _db.UpsellActions.AsNoTracking().Where(a => customerIds.Contains(a.CustomerId) && a.ProductId != null && a.At >= DateTime.Now.AddDays(-SuppressDays))
            .Select(a => new { a.CustomerId, a.ProductId }).ToListAsync()).Select(a => (a.CustomerId, a.ProductId!.Value)).ToHashSet();
        var result = new List<UpsellSuggestion>();
        if (m.Buyers < 3) return result;
        foreach (var cid in customerIds)
        {
            var owned = m.Owned.GetValueOrDefault(cid) ?? new HashSet<int>();
            var ind = m.Industry.GetValueOrDefault(cid);
            var indSize = string.IsNullOrWhiteSpace(ind) ? 0 : m.IndustrySize.GetValueOrDefault(ind);
            var list = new List<UpsellSuggestion>();
            foreach (var (pid, buyers) in m.Count)
            {
                if (owned.Contains(pid) || suppressed.Contains((cid, pid)) || !m.Products.ContainsKey(pid)) continue;
                var baseRate = (double)buyers / m.Buyers;
                // (1) Mua cùng: độ tin cậy cao nhất qua các sản phẩm khách đã có (tối thiểu 2 khách cùng mua, lift > 1.1)
                double bestConf = 0; int? from = null;
                foreach (var a in owned)
                {
                    var both = m.Pair.GetValueOrDefault((a, pid));
                    var na = m.Count.GetValueOrDefault(a);
                    if (both < 2 || na == 0) continue;
                    var conf = (double)both / na;
                    if (conf / baseRate < 1.1) continue;
                    if (conf > bestConf) { bestConf = conf; from = a; }
                }
                // (2) Phổ biến trong ngành (ngành có ít nhất 3 khách đã mua)
                double indShare = 0;
                if (indSize >= 3) indShare = (double)m.IndustryCount.GetValueOrDefault((ind!, pid)) / indSize;
                if (indShare <= baseRate) indShare = 0;   // không hơn mức chung → không phải tín hiệu ngành
                var score = (int)Math.Round(100 * (1 - (1 - bestConf) * (1 - indShare)));
                if (score < minScore) continue;
                var s = new UpsellSuggestion { CustomerId = cid, ProductId = pid, ProductName = m.Products[pid].Name, ProductCode = m.Products[pid].Code, Score = score, EstimatedValue = m.AvgValue.GetValueOrDefault(pid) };
                if (from.HasValue) s.Reasons.Add(I18n.T("{0:0}% khách mua \"{1}\" cũng mua sản phẩm này", bestConf * 100, m.Products.GetValueOrDefault(from.Value).Name));
                if (indShare > 0) s.Reasons.Add(I18n.T("{0:0}% khách ngành {1} đã dùng", indShare * 100, ind!));
                list.Add(s);
            }
            result.AddRange(list.OrderByDescending(s => s.Score).ThenByDescending(s => s.EstimatedValue).Take(perCustomer));
        }
        return result;
    }

    /// <summary>Khách quá chu kỳ mua lại: ít nhất 3 lần mua, đã quá 1,5 lần khoảng cách trung bình và hơn 60 ngày</summary>
    public async Task<List<RepurchaseSuggestion>> RepurchaseAsync(IReadOnlyCollection<int> customerIds)
    {
        var m = await ModelAsync();
        var suppressed = (await _db.UpsellActions.AsNoTracking().Where(a => customerIds.Contains(a.CustomerId) && a.ProductId == null && a.At >= DateTime.Now.AddDays(-SuppressDays))
            .Select(a => a.CustomerId).ToListAsync()).ToHashSet();
        var today = DateTime.Today;
        var list = new List<RepurchaseSuggestion>();
        foreach (var cid in customerIds)
        {
            if (suppressed.Contains(cid) || !m.Purchases.TryGetValue(cid, out var p)) continue;
            var dates = p.Select(x => x.Date).Distinct().OrderBy(d => d).ToList();
            if (dates.Count < 3) continue;
            var avg = (dates[^1] - dates[0]).TotalDays / (dates.Count - 1);
            if (avg < 7) continue;
            var since = (today - dates[^1]).TotalDays;
            if (since < 60 || since < avg * 1.5) continue;
            list.Add(new RepurchaseSuggestion { CustomerId = cid, Purchases = dates.Count, AvgIntervalDays = (int)Math.Round(avg), DaysSinceLast = (int)since, LastPurchase = dates[^1], AvgOrderValue = Math.Round(p.Average(x => x.Total), 0) });
        }
        return list.OrderByDescending(r => r.AvgOrderValue).ToList();
    }
}

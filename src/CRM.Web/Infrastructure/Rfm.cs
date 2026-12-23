using CRM.Web.Data;
using CRM.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Infrastructure;

/// <summary>Cấu hình phân khúc RFM (AppSettings "rfm")</summary>
public class RfmSettings
{
    public const string Key = "rfm";
    /// <summary>Số tháng gần nhất để tính tần suất (F) và giá trị (M)</summary>
    public int WindowMonths { get; set; } = 12;
}

/// <summary>Kết quả RFM của một khách hàng</summary>
public record RfmRow(int CustomerId, int RecencyDays, int Frequency, decimal Monetary, int R, int F, int M, RfmSegment Segment)
{
    public string Score => $"{R}{F}{M}";
}

/// <summary>
/// Phân khúc RFM theo hoá đơn đã phát hành: R = số ngày từ lần mua gần nhất, F = số hoá đơn trong kỳ, M = tổng giá trị trong kỳ.
/// Mỗi chỉ số được chấm 1–5 theo thứ hạng (chia 5 nhóm bằng nhau giữa các khách đã từng mua), rồi xếp nhóm theo R và F.
/// </summary>
public class RfmService
{
    private static readonly InvoiceStatus[] Billable = { InvoiceStatus.Issued, InvoiceStatus.PartiallyPaid, InvoiceStatus.Paid };
    private readonly CrmDbContext _db;
    private readonly SettingsStore _settings;
    public RfmService(CrmDbContext db, SettingsStore settings) { _db = db; _settings = settings; }

    public Task<RfmSettings> SettingsAsync() => _settings.GetAsync<RfmSettings>(RfmSettings.Key);

    /// <summary>Xếp nhóm theo điểm R (gần đây) và F (tần suất)</summary>
    public static RfmSegment Classify(int r, int f) => (r, f) switch
    {
        ( >= 4, >= 4) => RfmSegment.Champions,
        (3, >= 4) => RfmSegment.Loyal,
        ( <= 2, >= 4) => RfmSegment.CantLose,
        ( <= 2, >= 2) => RfmSegment.AtRisk,
        ( >= 4, 1) => RfmSegment.New,
        ( >= 3, _) when f is 2 or 3 => RfmSegment.Potential,
        (3, 1) => RfmSegment.NeedAttention,
        _ => RfmSegment.Hibernating
    };

    /// <summary>Gợi ý hành động cho từng nhóm (hiện trên trang phân khúc)</summary>
    public static string Advice(RfmSegment s) => I18n.T(s switch
    {
        RfmSegment.Champions => "Mua gần đây, mua nhiều và chi nhiều. Tri ân, mời giới thiệu khách mới, ưu tiên sản phẩm mới.",
        RfmSegment.Loyal => "Mua đều đặn. Gợi ý bán thêm, nâng hạng thành viên, xin đánh giá.",
        RfmSegment.Potential => "Mới mua lại vài lần. Ưu đãi để mua thường xuyên hơn, giới thiệu chương trình thành viên.",
        RfmSegment.New => "Vừa mua lần đầu. Chào mừng, hướng dẫn sử dụng, chăm sóc để có lần mua thứ hai.",
        RfmSegment.NeedAttention => "Mua một lần, không còn gần đây. Nhắc lại bằng ưu đãi có thời hạn.",
        RfmSegment.AtRisk => "Từng mua nhiều lần nhưng đã lâu không quay lại. Gọi hỏi thăm, ưu đãi kéo lại.",
        RfmSegment.CantLose => "Từng là khách lớn, đã lâu không mua. Quản lý liên hệ trực tiếp, tìm hiểu lý do.",
        _ => "Lâu không mua, ít giao dịch. Chiến dịch đánh thức chi phí thấp hoặc tạm dừng chăm sóc."
    });

    /// <summary>Tính RFM cho mọi khách hàng đã từng mua (bỏ qua phạm vi đơn vị và khách đã ẩn danh)</summary>
    public async Task<List<RfmRow>> ComputeAsync(CancellationToken ct = default)
    {
        var s = await SettingsAsync();
        var today = DateTime.Today;
        var since = today.AddMonths(-Math.Clamp(s.WindowMonths, 1, 120));
        var raw = await _db.Invoices.IgnoreQueryFilters()
            .Where(i => i.CustomerId != null && Billable.Contains(i.Status) && i.InvoiceDate <= today && i.Customer!.AnonymizedAt == null)
            .GroupBy(i => i.CustomerId!.Value)
            .Select(g => new
            {
                g.Key, Last = g.Max(i => i.InvoiceDate),
                F = g.Count(i => i.InvoiceDate >= since),
                M = g.Where(i => i.InvoiceDate >= since).Sum(i => (decimal?)i.Total) ?? 0
            }).ToListAsync(ct);
        if (raw.Count == 0) return new();
        var rec = raw.ToDictionary(x => x.Key, x => (today - x.Last.Date).Days);
        // Ít ngày hơn = tốt hơn → chấm theo số âm
        var r = Quintiles(raw.Select(x => (x.Key, (decimal)-rec[x.Key])));
        var f = Quintiles(raw.Select(x => (x.Key, (decimal)x.F)));
        var m = Quintiles(raw.Select(x => (x.Key, x.M)));
        return raw.Select(x =>
        {
            // Không mua trong kỳ thì F, M = 1 dù thứ hạng thế nào
            var fs = x.F == 0 ? 1 : f[x.Key]; var ms = x.F == 0 ? 1 : m[x.Key];
            return new RfmRow(x.Key, rec[x.Key], x.F, x.M, r[x.Key], fs, ms, Classify(r[x.Key], fs));
        }).ToList();
    }

    /// <summary>Chia 5 nhóm theo thứ hạng; các giá trị bằng nhau cùng điểm</summary>
    public static Dictionary<int, int> Quintiles(IEnumerable<(int Id, decimal Value)> items)
    {
        var list = items.OrderBy(x => x.Value).ToList();
        var result = new Dictionary<int, int>();
        if (list.Count == 0) return result;
        if (list[0].Value == list[^1].Value) { foreach (var x in list) result[x.Id] = 3; return result; }
        var i = 0;
        while (i < list.Count)
        {
            var j = i;
            while (j + 1 < list.Count && list[j + 1].Value == list[i].Value) j++;
            // Điểm theo vị trí giữa của nhóm giá trị bằng nhau
            var score = Math.Clamp(1 + (int)Math.Floor(5.0 * ((i + j) / 2.0) / list.Count), 1, 5);
            for (var k = i; k <= j; k++) result[list[k].Id] = score;
            i = j + 1;
        }
        return result;
    }

    /// <summary>Tính lại và lưu phân khúc lên khách hàng (cập nhật thẳng xuống CSDL: không ghi nhật ký thay đổi, không bắn webhook). Trả về số khách đổi nhóm.</summary>
    public async Task<int> RecalculateAsync(CancellationToken ct = default)
    {
        var rows = await ComputeAsync(ct);
        var now = DateTime.Now;
        var current = await _db.Customers.IgnoreQueryFilters().Where(c => c.RfmSegment != null || c.RfmScore != null)
            .Select(c => new { c.Id, c.RfmSegment, c.RfmScore }).ToDictionaryAsync(c => c.Id, ct);
        var changed = 0;
        foreach (var g in rows.Where(x => !current.TryGetValue(x.CustomerId, out var c) || c.RfmSegment != x.Segment || c.RfmScore != x.Score)
                     .GroupBy(x => (x.Segment, x.Score)))
        {
            var ids = g.Select(x => x.CustomerId).ToList();
            var (seg, score) = g.Key;
            changed += await _db.Customers.IgnoreQueryFilters().Where(c => ids.Contains(c.Id))
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.RfmSegment, seg).SetProperty(c => c.RfmScore, score).SetProperty(c => c.RfmUpdatedAt, now), ct);
        }
        // Khách không còn hoá đơn (huỷ / xoá) hoặc đã ẩn danh: bỏ phân khúc
        var keep = rows.Select(x => x.CustomerId).ToHashSet();
        var stale = current.Keys.Where(id => !keep.Contains(id)).ToList();
        if (stale.Count > 0)
            changed += await _db.Customers.IgnoreQueryFilters().Where(c => stale.Contains(c.Id))
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.RfmSegment, (RfmSegment?)null).SetProperty(c => c.RfmScore, (string?)null).SetProperty(c => c.RfmUpdatedAt, now), ct);
        return changed;
    }

    /// <summary>Màu hiển thị của nhóm</summary>
    public static string Css(RfmSegment s) => s switch
    {
        RfmSegment.Champions => "success", RfmSegment.Loyal => "primary", RfmSegment.Potential => "info", RfmSegment.New => "info",
        RfmSegment.NeedAttention => "warning", RfmSegment.AtRisk => "warning", RfmSegment.CantLose => "danger", _ => "secondary"
    };
}

using CRM.Web.Data;
using CRM.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Infrastructure;

/// <summary>Một quy tắc chu kỳ chăm sóc: khách thuộc hạng thành viên / nhóm RFM thì phải được liên hệ ít nhất mỗi Days ngày</summary>
public class CareRule
{
    public string? Name { get; set; }
    public int? TierId { get; set; }
    public RfmSegment? Rfm { get; set; }
    public int Days { get; set; } = 30;
}

/// <summary>Cấu hình lịch chăm sóc định kỳ (AppSettings "care.cadence")</summary>
public class CareSettings
{
    public const string Key = "care.cadence";
    public bool Enabled { get; set; } = true;
    /// <summary>Chu kỳ mặc định cho khách đang mua hàng / đối tác (0 = chỉ áp quy tắc và chu kỳ riêng)</summary>
    public int DefaultDays { get; set; } = 60;
    /// <summary>Tự giao việc chăm sóc cho người phụ trách</summary>
    public bool AutoTask { get; set; } = true;
    /// <summary>Giao việc trước hạn (ngày)</summary>
    public int LeadDays { get; set; } = 3;
    /// <summary>Mỗi người phụ trách giữ tối đa bấy nhiêu việc chăm sóc đang mở (0 = không giới hạn) – tránh dồn hàng trăm việc khi mới bật</summary>
    public int MaxOpenPerOwner { get; set; } = 10;
    public List<CareRule> Rules { get; set; } = new()
    {
        new() { Name = "Khách VIP", Rfm = RfmSegment.Champions, Days = 14 },
        new() { Name = "Không thể để mất", Rfm = RfmSegment.CantLose, Days = 14 },
        new() { Name = "Có nguy cơ rời bỏ", Rfm = RfmSegment.AtRisk, Days = 21 },
        new() { Name = "Trung thành", Rfm = RfmSegment.Loyal, Days = 30 }
    };

    /// <summary>Chu kỳ của khách: riêng của khách → ngắn nhất trong các quy tắc khớp → mặc định; null = không theo dõi</summary>
    public int? IntervalFor(int? own, CustomerType type, int? tierId, RfmSegment? rfm)
    {
        if (own is > 0) return own;
        if (type is not (CustomerType.Customer or CustomerType.Partner)) return null;
        var matched = Rules.Where(r => r.Days > 0 && (r.TierId == null || r.TierId == tierId) && (r.Rfm == null || r.Rfm == rfm) && (r.TierId != null || r.Rfm != null))
            .Select(r => r.Days).DefaultIfEmpty(0).Min();
        if (matched > 0 && (DefaultDays <= 0 || matched < DefaultDays)) return matched;
        return DefaultDays > 0 ? DefaultDays : matched > 0 ? matched : null;
    }
}

/// <summary>Tình trạng chăm sóc của một khách</summary>
public record CareRow(int CustomerId, string Code, string Name, int? OwnerId, string? OwnerName, int Interval, DateTime? LastContact, ActivityType? LastType, DateTime Due)
{
    public int DaysOverdue(DateTime today) => (today - Due.Date).Days;
}

/// <summary>Lịch chăm sóc định kỳ: tính hạn liên hệ theo chu kỳ, giao việc khi đến hạn, ghi nhận liên hệ nhanh</summary>
public class CareService
{
    private readonly CrmDbContext _db;
    private readonly SettingsStore _settings;
    private readonly NotificationService _notify;
    public CareService(CrmDbContext db, SettingsStore settings, NotificationService notify) { _db = db; _settings = settings; _notify = notify; }

    public Task<CareSettings> SettingsAsync() => _settings.GetAsync<CareSettings>(CareSettings.Key);

    /// <summary>
    /// Tính hạn chăm sóc cho các khách (đã lọc quyền xem). Liên hệ gần nhất = hoạt động đã hoàn thành gần nhất gắn khách
    /// (cuộc gọi, cuộc họp, email, công việc); chưa có thì tính từ ngày tạo khách.
    /// </summary>
    public async Task<List<CareRow>> ComputeAsync(IQueryable<Customer> customers, CancellationToken ct = default)
    {
        var s = await SettingsAsync();
        if (!s.Enabled) return new();
        var list = await customers.AsNoTracking().Where(c => c.AnonymizedAt == null && c.Type != CustomerType.Inactive)
            .Select(c => new { c.Id, c.Code, c.Name, c.OwnerId, OwnerName = c.Owner != null ? c.Owner.FullName : null, c.Type, c.LoyaltyTierId, c.RfmSegment, c.CareIntervalDays, c.CreatedAt })
            .ToListAsync(ct);
        var withInterval = list.Select(c => (c, interval: s.IntervalFor(c.CareIntervalDays, c.Type, c.LoyaltyTierId, c.RfmSegment))).Where(x => x.interval.HasValue).ToList();
        if (withInterval.Count == 0) return new();
        var ids = withInterval.Select(x => x.c.Id).ToList();
        var last = (await _db.Activities.IgnoreQueryFilters().AsNoTracking()
                .Where(a => a.CustomerId != null && ids.Contains(a.CustomerId.Value) && a.Status == ActivityStatus.Completed)
                .Select(a => new { CustomerId = a.CustomerId!.Value, When = a.CompletedAt ?? a.DueDate, a.Type }).ToListAsync(ct))
            .GroupBy(a => a.CustomerId).ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.When).First());
        return withInterval.Select(x =>
        {
            var l = last.GetValueOrDefault(x.c.Id);
            var from = (l?.When ?? x.c.CreatedAt).Date;
            return new CareRow(x.c.Id, x.c.Code, x.c.Name, x.c.OwnerId, x.c.OwnerName, x.interval!.Value, l?.When, l?.Type, from.AddDays(x.interval.Value));
        }).ToList();
    }

    /// <summary>Chạy định kỳ: giao việc chăm sóc cho khách đến hạn (trước LeadDays ngày), mỗi hạn một lần. Trả về số việc đã giao.</summary>
    public async Task<int> RunAsync(CancellationToken ct = default)
    {
        var s = await SettingsAsync();
        if (!s.Enabled || !s.AutoTask) return 0;
        var today = DateTime.Today;
        var due = (await ComputeAsync(_db.Customers.IgnoreQueryFilters(), ct)).Where(r => r.Due <= today.AddDays(Math.Max(0, s.LeadDays)) && r.OwnerId.HasValue).ToList();
        if (due.Count == 0) return 0;
        var ids = due.Select(r => r.CustomerId).ToList();
        var assigned = await _db.Customers.IgnoreQueryFilters().Where(c => ids.Contains(c.Id)).Select(c => new { c.Id, c.CareTaskDue }).ToDictionaryAsync(c => c.Id, c => c.CareTaskDue, ct);
        // Mỗi người tối đa MaxOpenPerOwner việc chăm sóc đang mở; ưu tiên khách quá hạn lâu nhất
        var open = await _db.Activities.IgnoreQueryFilters().Where(a => a.Status == ActivityStatus.Planned && a.OwnerId != null && (a.Subject.StartsWith(PrefixVi) || a.Subject.StartsWith(PrefixEn)))
            .GroupBy(a => a.OwnerId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var pick = new List<CareRow>();
        foreach (var g in due.Where(r => assigned.GetValueOrDefault(r.CustomerId) != r.Due).GroupBy(r => r.OwnerId!.Value))
        {
            var room = s.MaxOpenPerOwner > 0 ? Math.Max(0, s.MaxOpenPerOwner - open.GetValueOrDefault(g.Key)) : int.MaxValue;
            pick.AddRange(g.OrderBy(r => r.Due).Take(room));
        }
        pick = pick.OrderBy(r => r.Due).Take(300).ToList();
        var n = 0;
        foreach (var r in pick)
        {
            _db.Activities.Add(new Activity
            {
                Type = ActivityType.Call, Subject = Cut(I18n.T("Chăm sóc định kỳ: {0}", r.Name), 200), DueDate = (r.Due < today ? today : r.Due).AddHours(9),
                OwnerId = r.OwnerId, CustomerId = r.CustomerId, Priority = r.Due < today ? Priority.High : Priority.Normal, Status = ActivityStatus.Planned, CreatedAt = DateTime.Now,
                Description = Cut(r.LastContact.HasValue
                    ? I18n.T("Chu kỳ {0} ngày, liên hệ gần nhất {1}. Gọi / gặp hỏi thăm, ghi kết quả khi hoàn thành.", r.Interval, r.LastContact.Value.ToString("dd/MM/yyyy"))
                    : I18n.T("Chu kỳ {0} ngày, chưa có liên hệ nào được ghi nhận. Gọi / gặp hỏi thăm, ghi kết quả khi hoàn thành.", r.Interval), 2000)
            });
            _notify.Add(r.OwnerId, "task", I18n.T("Đến hạn chăm sóc {0} (chu kỳ {1} ngày)", r.Name, r.Interval), $"/Customers/Details/{r.CustomerId}");
            n++;
        }
        if (n == 0) return 0;
        await _db.SaveChangesAsync(ct);
        // Ghi hạn đã giao việc (cập nhật hàng loạt, không cần nhật ký thay đổi khách hàng)
        foreach (var g in pick.GroupBy(r => r.Due))
        {
            var gids = g.Select(r => r.CustomerId).ToList();
            await _db.Customers.IgnoreQueryFilters().Where(c => gids.Contains(c.Id)).ExecuteUpdateAsync(x => x.SetProperty(c => c.CareTaskDue, g.Key), ct);
        }
        return n;
    }

    /// <summary>
    /// Ghi nhận nhanh đã liên hệ khách. Có việc chăm sóc đang mở thì hoàn thành chính việc đó (đổi kiểu liên hệ, ghi kết quả),
    /// các việc chăm sóc mở còn lại chuyển Đã huỷ; không có thì tạo hoạt động đã hoàn thành mới.
    /// </summary>
    public async Task LogContactAsync(int customerId, ActivityType type, string? note, int userId)
    {
        var name = await _db.Customers.IgnoreQueryFilters().Where(c => c.Id == customerId).Select(c => c.Name).FirstAsync();
        var now = DateTime.Now;
        var result = string.IsNullOrWhiteSpace(note) ? null : Cut(note.Trim(), 2000);
        // Việc do tác vụ nền tạo có thể khác ngôn ngữ với người đang ghi nhận

        var open = await _db.Activities.Where(a => a.CustomerId == customerId && a.Status == ActivityStatus.Planned && (a.Subject.StartsWith(PrefixVi) || a.Subject.StartsWith(PrefixEn)))
            .OrderBy(a => a.DueDate).ToListAsync();
        if (open.Count == 0)
            _db.Activities.Add(new Activity
            {
                Type = type, Subject = Cut(I18n.T("Chăm sóc định kỳ: {0}", name), 200), DueDate = now, CompletedAt = now, Status = ActivityStatus.Completed,
                OwnerId = userId, CustomerId = customerId, Priority = Priority.Normal, Description = result, CreatedAt = now
            });
        foreach (var a in open)
        {
            if (a == open[0])
            {
                a.Type = type; a.Status = ActivityStatus.Completed; a.CompletedAt = now;
                if (result != null) a.Description = result;
            }
            else a.Status = ActivityStatus.Cancelled;
        }
        await _db.SaveChangesAsync();
    }

    // Việc do tác vụ nền tạo có thể khác ngôn ngữ với người đang xem / ghi nhận
    private const string PrefixVi = "Chăm sóc định kỳ: ", PrefixEn = "Periodic care: ";
    private static string Cut(string s, int n) => s.Length <= n ? s : s[..n];
}

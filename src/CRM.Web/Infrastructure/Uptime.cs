using System.Globalization;
using CRM.Web.Data;
using CRM.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Infrastructure;

/// <summary>
/// Theo dõi thời gian hoạt động: cứ 5 phút ghi "nhịp tim" vào AppSettings. Nếu lần ghi trước cách quá 15 phút
/// (ứng dụng tắt, máy / Docker khởi động lại, hoặc mất kết nối CSDL) thì báo cho quản trị hệ thống:
/// thông báo trong ứng dụng và email (nếu đã cấu hình máy chủ gửi thư).
/// </summary>
public class UptimeWorker : BackgroundService
{
    public const string Key = "ops.heartbeat";
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan DownAfter = TimeSpan.FromMinutes(15);

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<UptimeWorker> _log;
    public UptimeWorker(IServiceScopeFactory scopes, ILogger<UptimeWorker> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                await BeatAsync(scope.ServiceProvider, DateTime.Now, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested) { _log.LogWarning(ex, "Không ghi được nhịp hoạt động (có thể mất kết nối CSDL)"); }
            try { await Task.Delay(Interval, ct); } catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>Ghi nhịp; trả về khoảng ngừng đã phát hiện (null = không ngừng)</summary>
    public static async Task<(DateTime From, DateTime To)?> BeatAsync(IServiceProvider sp, DateTime now, CancellationToken ct = default)
    {
        var db = sp.GetRequiredService<CrmDbContext>();
        var row = await db.AppSettings.FirstOrDefaultAsync(s => s.Key == Key, ct);
        DateTime? last = row != null && DateTime.TryParse(row.Value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t : null;
        if (row == null) db.AppSettings.Add(row = new AppSetting { Key = Key });
        row.Value = now.ToString("o", CultureInfo.InvariantCulture);
        row.UpdatedAt = now;

        (DateTime, DateTime)? gap = last.HasValue && now - last.Value > DownAfter ? (last.Value, now) : null;
        if (gap is var (from, to))
        {
            var duration = to - from;
            var title = I18n.T("CRM đã ngừng hoạt động khoảng {0}", Duration(duration));
            var body = I18n.T("Từ {0} đến {1}. Nguyên nhân thường gặp: máy chủ hoặc Docker khởi động lại, CSDL dừng, mất kết nối CSDL.", from.ToString("HH:mm dd/MM/yyyy"), to.ToString("HH:mm dd/MM/yyyy"));
            var admins = await db.Users.Where(u => u.IsActive && u.Role == AppRoles.Admin).Select(u => new { u.Id, u.Email }).ToListAsync(ct);
            var notify = sp.GetRequiredService<NotificationService>();
            foreach (var a in admins) notify.Add(a.Id, "security", title, "/Audit", body: body, key: "uptime:" + from.ToString("yyyyMMddHHmm"));
            var smtp = await sp.GetRequiredService<SettingsStore>().GetAsync<SmtpSettings>(SmtpSettings.Key);
            var recipients = string.Join(",", admins.Select(a => a.Email).Where(e => !string.IsNullOrWhiteSpace(e)));
            if (smtp.IsReady && recipients.Length > 0)
                sp.GetRequiredService<EmailService>().Queue(recipients, "[CRM] " + title, EmailService.ToHtml(body));
            sp.GetRequiredService<ILogger<UptimeWorker>>().LogWarning("Phát hiện CRM ngừng từ {From} đến {To}", from, to);
        }
        await db.SaveChangesAsync(ct);
        return gap;
    }

    public static string Duration(TimeSpan d) =>
        d.TotalDays >= 1 ? I18n.T("{0} ngày {1} giờ", (int)d.TotalDays, d.Hours)
        : d.TotalHours >= 1 ? I18n.T("{0} giờ {1} phút", (int)d.TotalHours, d.Minutes)
        : I18n.T("{0} phút", (int)d.TotalMinutes);
}

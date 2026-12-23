using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

/// <summary>Tích hợp hệ thống ngoài: khóa API (REST /api/v1), webhook gửi sự kiện, tài liệu API. Chỉ quản trị.</summary>
[Authorize(Roles = AppRoles.Admin)]
public class IntegrationsController : CrmControllerBase
{
    private readonly WebhookService _hooks;
    public IntegrationsController(CrmDbContext db, WebhookService hooks) : base(db) => _hooks = hooks;

    public async Task<IActionResult> Index()
    {
        ViewBag.Keys = await Db.ApiKeys.AsNoTracking().Include(k => k.User).OrderByDescending(k => k.IsActive).ThenByDescending(k => k.Id).ToListAsync();
        ViewBag.Hooks = await Db.WebhookSubscriptions.AsNoTracking().OrderByDescending(h => h.IsActive).ThenBy(h => h.Name).ToListAsync();
        var since = DateTime.Now.AddDays(-7);
        ViewBag.Stats = (await Db.WebhookDeliveries.Where(d => d.CreatedAt >= since).GroupBy(d => new { d.SubscriptionId, d.Status })
            .Select(g => new { g.Key.SubscriptionId, g.Key.Status, N = g.Count() }).ToListAsync())
            .GroupBy(x => x.SubscriptionId).ToDictionary(g => g.Key, g => g.ToDictionary(x => x.Status, x => x.N));
        ViewBag.Users = await Db.Users.AsNoTracking().Where(u => u.IsActive).OrderBy(u => u.FullName).Select(u => new { u.Id, u.FullName, u.Role }).ToListAsync();
        ViewBag.NewKey = TempData["NewKey"] as string;
        ViewBag.NewSecret = TempData["NewSecret"] as string;
        return View();
    }

    // ---------------- Khóa API ----------------

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateKey(string name, int userId, bool canWrite, DateTime? expiresAt)
    {
        if (string.IsNullOrWhiteSpace(name)) { TempData["Error"] = I18n.T("Vui lòng nhập tên khóa"); return RedirectToAction(nameof(Index)); }
        var user = await Db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.IsActive);
        if (user == null) { TempData["Error"] = I18n.T("Người dùng không hợp lệ"); return RedirectToAction(nameof(Index)); }
        var key = ApiKeys.NewKey();
        var k = new ApiKey
        {
            Name = name.Trim()[..Math.Min(100, name.Trim().Length)], Prefix = ApiKeys.PrefixOf(key), KeyHash = ApiKeys.Hash(key), UserId = user.Id, CanWrite = canWrite,
            ExpiresAt = expiresAt?.Date.AddDays(1).AddSeconds(-1), IsActive = true, CreatedById = CurrentUserId, CreatedAt = DateTime.Now
        };
        Db.ApiKeys.Add(k);
        await Db.SaveChangesAsync();
        AuditTrail.Write(Db, "ApiKey", k.Id, "Create", $"{k.Name} ({k.Prefix}…)", new[] { new AuditChange(I18n.T("Chạy với quyền của"), null, user.FullName), new AuditChange(I18n.T("Cho phép ghi"), null, canWrite ? I18n.T("Có") : I18n.T("Không")) });
        await Db.SaveChangesAsync();
        TempData["NewKey"] = key;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RevokeKey(int id)
    {
        var k = await Db.ApiKeys.FindAsync(id);
        if (k == null) return NotFound();
        k.IsActive = false;
        AuditTrail.Write(Db, "ApiKey", k.Id, "Revoke", $"{k.Name} ({k.Prefix}…)");
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã thu hồi khóa \"{0}\". Ứng dụng dùng khóa này sẽ không gọi được API nữa.", k.Name);
        return RedirectToAction(nameof(Index));
    }

    // ---------------- Webhook ----------------

    public async Task<IActionResult> Webhook(int? id)
    {
        var h = id.HasValue ? await Db.WebhookSubscriptions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) : new WebhookSubscription();
        if (h == null) return NotFound();
        if (id.HasValue)
            ViewBag.Deliveries = await Db.WebhookDeliveries.AsNoTracking().Where(d => d.SubscriptionId == id).OrderByDescending(d => d.Id).Take(50).ToListAsync();
        ViewBag.Secret = id.HasValue ? _hooks.Secret(h) : null;
        return View(h);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveWebhook(WebhookSubscription model, string[]? events, bool allEvents)
    {
        model.Name = model.Name?.Trim() ?? "";
        model.Url = model.Url?.Trim() ?? "";
        if (!Uri.TryCreate(model.Url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            ModelState.AddModelError(nameof(model.Url), I18n.T("Địa chỉ nhận phải là URL http(s) đầy đủ."));
        var selected = allEvents ? new[] { "*" } : (events ?? Array.Empty<string>()).Where(e => WebhookEvents.All.Any(a => a.Key == e)).ToArray();
        if (selected.Length == 0) ModelState.AddModelError("", I18n.T("Chọn ít nhất một sự kiện."));
        ModelState.Remove(nameof(model.Secret)); ModelState.Remove(nameof(model.Events));
        if (!ModelState.IsValid)
        {
            model.Events = string.Join(",", selected);
            if (model.Id > 0) ViewBag.Deliveries = new List<WebhookDelivery>();
            return View("Webhook", model);
        }
        WebhookSubscription h;
        if (model.Id == 0)
        {
            var secret = WebhookService.NewSecret();
            h = new WebhookSubscription { Secret = _hooks.ProtectSecret(secret), CreatedById = CurrentUserId, CreatedAt = DateTime.Now };
            Db.WebhookSubscriptions.Add(h);
            TempData["NewSecret"] = secret;
        }
        else
        {
            h = await Db.WebhookSubscriptions.FindAsync(model.Id) ?? throw new InvalidOperationException();
            if (!h.IsActive && model.IsActive) h.FailCount = 0;   // bật lại: đếm lỗi từ đầu
        }
        h.Name = model.Name; h.Url = model.Url; h.IsActive = model.IsActive; h.Events = string.Join(",", selected);
        await Db.SaveChangesAsync();
        WebhookRegistry.Invalidate();
        TempData["Success"] = I18n.T("Đã lưu webhook \"{0}\".", h.Name);
        return model.Id == 0 ? RedirectToAction(nameof(Index)) : RedirectToAction(nameof(Webhook), new { id = h.Id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RotateSecret(int id)
    {
        var h = await Db.WebhookSubscriptions.FindAsync(id);
        if (h == null) return NotFound();
        var secret = WebhookService.NewSecret();
        h.Secret = _hooks.ProtectSecret(secret);
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã tạo khóa ký mới. Cập nhật khóa này ở hệ thống nhận trước khi sự kiện tiếp theo được gửi.");
        return RedirectToAction(nameof(Webhook), new { id });
    }

    /// <summary>Gửi thử sự kiện "ping" ngay lập tức</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> TestWebhook(int id)
    {
        var h = await Db.WebhookSubscriptions.FindAsync(id);
        if (h == null) return NotFound();
        var d = new WebhookDelivery
        {
            SubscriptionId = h.Id, Subscription = h, Event = "ping", Payload = WebhookEvents.Body("ping", null, new { message = I18n.T("Kiểm tra kết nối webhook từ CRM"), webhook = h.Name }),
            CreatedAt = DateTime.Now, NextAttemptAt = null
        };
        Db.WebhookDeliveries.Add(d);
        await Db.SaveChangesAsync();
        await _hooks.SendAsync(d, HttpContext.RequestAborted);
        if (d.Status == WebhookDeliveryStatus.Pending) { d.Status = WebhookDeliveryStatus.Failed; d.NextAttemptAt = null; }   // gửi thử không thử lại
        await Db.SaveChangesAsync();
        TempData[d.Status == WebhookDeliveryStatus.Success ? "Success" : "Error"] = d.Status == WebhookDeliveryStatus.Success
            ? I18n.T("Gửi thử thành công (HTTP {0}).", d.ResponseCode)
            : I18n.T("Gửi thử thất bại: {0}", d.Error ?? "");
        return RedirectToAction(nameof(Webhook), new { id });
    }

    /// <summary>Gửi lại một sự kiện (đặt lại hàng đợi)</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Redeliver(long deliveryId)
    {
        var d = await Db.WebhookDeliveries.FindAsync(deliveryId);
        if (d == null) return NotFound();
        d.Status = WebhookDeliveryStatus.Pending; d.Attempts = 0; d.NextAttemptAt = DateTime.Now; d.Error = null;
        await Db.SaveChangesAsync();
        TempData["Success"] = I18n.T("Đã đưa sự kiện #{0} vào hàng đợi gửi lại.", d.Id);
        return RedirectToAction(nameof(Webhook), new { id = d.SubscriptionId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteWebhook(int id)
    {
        var h = await Db.WebhookSubscriptions.FindAsync(id);
        if (h == null) return NotFound();
        await Db.WebhookDeliveries.Where(d => d.SubscriptionId == id).ExecuteDeleteAsync();
        Db.WebhookSubscriptions.Remove(h);
        await Db.SaveChangesAsync();
        WebhookRegistry.Invalidate();
        TempData["Success"] = I18n.T("Đã xóa webhook \"{0}\".", h.Name);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Tài liệu API (mở được cho mọi quản trị)</summary>
    public IActionResult Docs() => View();
}

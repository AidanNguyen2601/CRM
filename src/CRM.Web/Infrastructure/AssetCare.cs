using CRM.Web.Data;
using CRM.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Infrastructure;

/// <summary>Bảo hành & bảo trì định kỳ: tạo thiết bị từ hoá đơn, giao việc bảo trì đến hạn, báo sắp hết bảo hành, ghi nhận lần bảo trì</summary>
public class AssetCareService
{
    /// <summary>Giao việc bảo trì trước ngày đến hạn (ngày)</summary>
    public const int MaintenanceLeadDays = 7;
    /// <summary>Báo người phụ trách trước khi hết bảo hành (ngày) để chào gia hạn / hợp đồng dịch vụ</summary>
    public const int WarrantyNoticeDays = 30;

    private readonly CrmDbContext _db;
    private readonly NotificationService _notify;
    public AssetCareService(CrmDbContext db, NotificationService notify) { _db = db; _notify = notify; }

    /// <summary>Hoá đơn phát hành: mỗi dòng hàng hoá có bảo hành / chu kỳ bảo trì thành một thiết bị của khách (không tạo lại nếu đã có)</summary>
    public async Task<int> CreateFromInvoiceAsync(Invoice inv, int? userId)
    {
        if (inv.CustomerId is not int cid || await _db.CustomerAssets.AnyAsync(a => a.InvoiceId == inv.Id)) return 0;
        var lines = await _db.InvoiceLines.AsNoTracking().Where(l => l.InvoiceId == inv.Id && l.ProductId != null).OrderBy(l => l.SortOrder).ToListAsync();
        var ids = lines.Select(l => l.ProductId!.Value).Distinct().ToList();
        var products = await _db.Products.AsNoTracking().Where(p => ids.Contains(p.Id) && p.Type == ProductType.Goods && (p.WarrantyMonths > 0 || p.MaintenanceMonths > 0))
            .ToDictionaryAsync(p => p.Id);
        var start = inv.InvoiceDate.Date;
        var n = 0;
        foreach (var l in lines)
        {
            if (!products.TryGetValue(l.ProductId!.Value, out var p) || l.Quantity <= 0) continue;
            _db.CustomerAssets.Add(new CustomerAsset
            {
                CustomerId = cid, ProductId = p.Id, Name = (string.IsNullOrWhiteSpace(l.Description) ? p.Name : l.Description).Trim() is var nm && nm.Length > 200 ? nm[..200] : nm,
                Quantity = l.Quantity, InvoiceId = inv.Id, ContractId = inv.ContractId, InstalledAt = start,
                WarrantyEnd = p.WarrantyMonths > 0 ? start.AddMonths(p.WarrantyMonths.Value).AddDays(-1) : null,
                MaintenanceMonths = p.MaintenanceMonths > 0 ? p.MaintenanceMonths : null,
                NextMaintenanceDate = p.MaintenanceMonths > 0 ? start.AddMonths(p.MaintenanceMonths.Value) : null,
                CreatedById = userId, CreatedAt = DateTime.Now
            });
            n++;
        }
        if (n > 0) await _db.SaveChangesAsync();
        return n;
    }

    /// <summary>Chạy định kỳ: giao việc bảo trì sắp đến hạn và báo thiết bị sắp hết bảo hành. Trả về (việc bảo trì, báo bảo hành).</summary>
    public async Task<(int Tasks, int Warranty)> RunAsync(CancellationToken ct = default)
    {
        var today = DateTime.Today;
        var dueBy = today.AddDays(MaintenanceLeadDays);
        var due = await _db.CustomerAssets.Include(a => a.Customer)
            .Where(a => !a.IsRetired && a.NextMaintenanceDate != null && a.NextMaintenanceDate <= dueBy && (a.MaintenanceTaskFor == null || a.MaintenanceTaskFor != a.NextMaintenanceDate))
            .OrderBy(a => a.NextMaintenanceDate).Take(500).ToListAsync(ct);
        foreach (var a in due)
        {
            var c = a.Customer!;
            var when = a.NextMaintenanceDate!.Value.Date;
            _db.Activities.Add(new Activity
            {
                Type = ActivityType.Task, Subject = Cut(I18n.T("Bảo trì định kỳ: {0} – {1}", a.Name, c.Name), 200), DueDate = (when < today ? today : when).AddHours(9),
                OwnerId = c.OwnerId, CustomerId = c.Id, Priority = Priority.Normal, Status = ActivityStatus.Planned, CreatedAt = DateTime.Now,
                Description = Cut(I18n.T("Thiết bị {0}{1}, hạn bảo trì {2}. Sau khi làm xong, ghi nhận lần bảo trì ở trang thiết bị để hệ thống tính lần kế tiếp.",
                    a.Name, string.IsNullOrEmpty(a.SerialNumber) ? "" : " (" + a.SerialNumber + ")", when.ToString("dd/MM/yyyy")), 2000)
            });
            _notify.Add(c.OwnerId, "task", I18n.T("Đến hạn bảo trì {0} của {1} ngày {2}", a.Name, c.Name, when.ToString("dd/MM/yyyy")), $"/Assets/Details/{a.Id}");
            a.MaintenanceTaskFor = a.NextMaintenanceDate;
        }
        var warnBy = today.AddDays(WarrantyNoticeDays);
        var expiring = await _db.CustomerAssets.Include(a => a.Customer)
            .Where(a => !a.IsRetired && a.WarrantyEnd != null && a.WarrantyEnd >= today && a.WarrantyEnd <= warnBy && a.WarrantyNotifiedAt == null)
            .OrderBy(a => a.WarrantyEnd).Take(500).ToListAsync(ct);
        foreach (var a in expiring)
        {
            _notify.Add(a.Customer!.OwnerId, "renewal", I18n.T("{0} của {1} hết bảo hành ngày {2} – chào gia hạn bảo hành / hợp đồng dịch vụ", a.Name, a.Customer.Name, a.WarrantyEnd!.Value.ToString("dd/MM/yyyy")), $"/Assets/Details/{a.Id}");
            a.WarrantyNotifiedAt = DateTime.Now;
        }
        if (due.Count + expiring.Count > 0) await _db.SaveChangesAsync(ct);
        return (due.Count, expiring.Count);
    }

    // ================== Hợp đồng dịch vụ ==================

    /// <summary>Phạm vi hợp đồng dịch vụ của một thiết bị: hợp đồng còn hiệu lực, năm hợp đồng hiện tại, số lần đã dùng / được phép</summary>
    public record Coverage(Contract Contract, string? SlaName, DateTime YearFrom, DateTime YearTo, int Used, int? Quota)
    {
        public bool OverQuota => Quota.HasValue && Used > Quota.Value;
        public int? Left => Quota.HasValue ? Math.Max(0, Quota.Value - Used) : null;
    }

    public static bool IsInForce(Contract c, DateTime day) =>
        c.Status == ContractStatus.Active && (c.StartDate == null || c.StartDate.Value.Date <= day) && (c.EndDate == null || c.EndDate.Value.Date >= day);

    /// <summary>Năm hợp đồng chứa ngày day (tính từ ngày bắt đầu, mỗi năm một kỳ)</summary>
    public static (DateTime From, DateTime To) ContractYear(Contract c, DateTime day)
    {
        var start = (c.StartDate ?? c.SignDate ?? day).Date;
        var years = Math.Max(0, day.Year - start.Year - (day.DayOfYear < start.DayOfYear ? 1 : 0));
        var from = start.AddYears(years);
        if (from > day) from = from.AddYears(-1);
        return (from, from.AddYears(1).AddDays(-1));
    }

    public async Task<Coverage?> CoverageAsync(CustomerAsset a, DateTime? day = null)
    {
        if (a.ServiceContractId is not int cid) return null;
        var c = await _db.Contracts.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == cid);
        var d = (day ?? DateTime.Today).Date;
        if (c == null || !IsInForce(c, d)) return null;
        var (from, to) = ContractYear(c, d);
        var used = await _db.AssetVisits.CountAsync(v => v.AssetId == a.Id && v.ContractId == cid && v.VisitDate >= from && v.VisitDate <= to);
        var sla = c.SlaPolicyId.HasValue ? await _db.SlaPolicies.Where(p => p.Id == c.SlaPolicyId).Select(p => p.Name).FirstOrDefaultAsync() : null;
        return new Coverage(c, sla, from, to, used, c.ServiceVisitsPerYear);
    }

    /// <summary>Phiếu hỗ trợ gắn thiết bị đang trong hợp đồng dịch vụ còn hiệu lực → gắn hợp đồng để áp SLA của hợp đồng (chưa lưu)</summary>
    public async Task AttachTicketAsync(Ticket t)
    {
        if (t.AssetId is not int aid) return;
        var a = await _db.CustomerAssets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == aid);
        if (a == null || a.CustomerId != t.CustomerId) { t.AssetId = null; return; }
        if (t.ContractId == null && a.ServiceContractId is int cid
            && await _db.Contracts.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(c => c.Id == cid) is { } c && IsInForce(c, DateTime.Today))
            t.ContractId = c.Id;
        if (t.ProductId == null) t.ProductId = a.ProductId;
    }

    /// <summary>Gắn thiết bị vào hợp đồng dịch vụ; thiết bị chưa có chu kỳ bảo trì thì lấy theo số lần bảo trì / năm của hợp đồng</summary>
    public async Task<int> LinkAsync(Contract c, IEnumerable<int> assetIds)
    {
        var ids = assetIds.Distinct().ToList();
        var assets = await _db.CustomerAssets.Where(a => ids.Contains(a.Id) && a.CustomerId == c.CustomerId && !a.IsRetired).ToListAsync();
        foreach (var a in assets)
        {
            a.ServiceContractId = c.Id;
            if (a.MaintenanceMonths == null && c.ServiceVisitsPerYear is int n && n > 0)
            {
                a.MaintenanceMonths = Math.Max(1, 12 / n);
                a.NextMaintenanceDate ??= (a.LastMaintenanceDate ?? (c.StartDate ?? DateTime.Today)).Date.AddMonths(a.MaintenanceMonths.Value);
            }
        }
        await _db.SaveChangesAsync();
        return assets.Count;
    }

    /// <summary>Hợp đồng gia hạn được ký → các thiết bị của hợp đồng cũ chuyển sang hợp đồng mới</summary>
    public async Task<int> MoveToRenewalAsync(Contract renewed)
    {
        if (renewed.RenewedFromId is not int old) return 0;
        var n = await _db.CustomerAssets.Where(a => a.ServiceContractId == old).ExecuteUpdateAsync(s => s.SetProperty(a => a.ServiceContractId, renewed.Id));
        return n;
    }

    /// <summary>Ghi nhận một lần bảo trì / sửa chữa / bảo hành; bảo trì định kỳ thì tính lại ngày bảo trì kế tiếp</summary>
    public async Task RecordVisitAsync(CustomerAsset a, AssetVisit v, int? userId)
    {
        v.AssetId = a.Id; v.CreatedById = userId; v.CreatedAt = DateTime.Now;
        // Thiết bị đang trong hợp đồng dịch vụ (vào ngày thực hiện) → lần này tính theo hợp đồng
        if (await CoverageAsync(a, v.VisitDate) is { } cov && v.Kind is AssetVisitKind.Maintenance or AssetVisitKind.Repair or AssetVisitKind.Inspection)
        {
            v.ContractId = cov.Contract.Id;
            if (cov.Quota.HasValue && cov.Used + 1 > cov.Quota.Value)
            {
                var owner = await _db.Customers.IgnoreQueryFilters().Where(c => c.Id == a.CustomerId).Select(c => c.OwnerId).FirstOrDefaultAsync();
                _notify.Add(owner, "renewal", I18n.T("{0}: lần bảo trì thứ {1} vượt {2} lần / năm của hợp đồng {3} – cân nhắc tính phí", a.Name, cov.Used + 1, cov.Quota.Value, cov.Contract.Number), $"/Assets/Details/{a.Id}");
            }
        }
        _db.AssetVisits.Add(v);
        if (v.Kind is AssetVisitKind.Maintenance or AssetVisitKind.Inspection)
        {
            if (a.LastMaintenanceDate == null || v.VisitDate.Date >= a.LastMaintenanceDate) a.LastMaintenanceDate = v.VisitDate.Date;
            if (a.MaintenanceMonths > 0 && v.Kind == AssetVisitKind.Maintenance) a.NextMaintenanceDate = a.LastMaintenanceDate!.Value.AddMonths(a.MaintenanceMonths.Value);
        }
        await _db.SaveChangesAsync();
    }

    private static string Cut(string s, int n) => s.Length <= n ? s : s[..n];
}

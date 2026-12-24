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

    /// <summary>Ghi nhận một lần bảo trì / sửa chữa / bảo hành; bảo trì định kỳ thì tính lại ngày bảo trì kế tiếp</summary>
    public async Task RecordVisitAsync(CustomerAsset a, AssetVisit v, int? userId)
    {
        v.AssetId = a.Id; v.CreatedById = userId; v.CreatedAt = DateTime.Now;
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

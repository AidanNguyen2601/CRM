using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.ViewComponents;

public class ServiceAssetsModel
{
    public Contract Contract { get; set; } = null!;
    public string? SlaName { get; set; }
    public bool InForce { get; set; }
    public DateTime YearFrom { get; set; }
    public DateTime YearTo { get; set; }
    public List<(CustomerAsset Asset, int Used)> Linked { get; set; } = new();
    public List<CustomerAsset> Available { get; set; } = new();
}

/// <summary>Thiết bị được bảo trì / hỗ trợ theo hợp đồng dịch vụ: @await Component.InvokeAsync("ServiceAssets", new { contractId = c.Id })</summary>
public class ServiceAssetsViewComponent : ViewComponent
{
    private readonly CrmDbContext _db;
    public ServiceAssetsViewComponent(CrmDbContext db) => _db = db;

    public async Task<IViewComponentResult> InvokeAsync(int contractId)
    {
        var c = await _db.Contracts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == contractId);
        if (c == null) return Content("");
        var linked = await _db.CustomerAssets.AsNoTracking().Where(a => a.ServiceContractId == contractId).OrderBy(a => a.Name).ToListAsync();
        // Chỉ hiện với hợp đồng dịch vụ (có số lần bảo trì / SLA) hoặc đã có thiết bị gắn
        if (c.ServiceVisitsPerYear == null && c.SlaPolicyId == null && linked.Count == 0) return Content("");
        var day = DateTime.Today;
        var (from, to) = AssetCareService.ContractYear(c, day);
        var ids = linked.Select(a => a.Id).ToList();
        var used = await _db.AssetVisits.Where(v => ids.Contains(v.AssetId) && v.ContractId == contractId && v.VisitDate >= from && v.VisitDate <= to)
            .GroupBy(v => v.AssetId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        return View(new ServiceAssetsModel
        {
            Contract = c, InForce = AssetCareService.IsInForce(c, day), YearFrom = from, YearTo = to,
            SlaName = c.SlaPolicyId.HasValue ? await _db.SlaPolicies.Where(p => p.Id == c.SlaPolicyId).Select(p => p.Name).FirstOrDefaultAsync() : null,
            Linked = linked.Select(a => (a, used.GetValueOrDefault(a.Id))).ToList(),
            Available = await _db.CustomerAssets.AsNoTracking().Where(a => a.CustomerId == c.CustomerId && !a.IsRetired && a.ServiceContractId != contractId).OrderBy(a => a.Name).ToListAsync()
        });
    }
}

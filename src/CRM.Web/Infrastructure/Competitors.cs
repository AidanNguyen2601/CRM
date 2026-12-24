using CRM.Web.Data;
using CRM.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Infrastructure;

/// <summary>Thống kê thắng / thua khi đụng một đối thủ</summary>
public record CompetitorStat(int Id, string Name, bool IsActive, int Deals, int Open, int Won, int Lost, int LostToThem, decimal WonValue, decimal LostValue, decimal? PriceGap)
{
    /// <summary>Tỷ lệ thắng (%) trên các cơ hội đã chốt có đối thủ này</summary>
    public int? WinRate => Won + Lost == 0 ? null : (int)Math.Round(Won * 100m / (Won + Lost));
}

/// <summary>Đối thủ trên cơ hội và phân tích thắng / thua theo đối thủ (chỉ trên các cơ hội người dùng được xem)</summary>
public class CompetitorService
{
    private readonly CrmDbContext _db;
    public CompetitorService(CrmDbContext db) => _db = db;

    /// <summary>Cơ hội trong kỳ: đang mở, hoặc đã chốt (thắng / thua) trong khoảng ngày</summary>
    private static IQueryable<OpportunityCompetitor> InPeriod(IQueryable<OpportunityCompetitor> q, DateTime? from, DateTime? to)
    {
        if (from.HasValue) q = q.Where(x => x.Opportunity!.ClosedAt == null || x.Opportunity.ClosedAt >= from);
        if (to.HasValue) { var end = to.Value.Date.AddDays(1); q = q.Where(x => x.Opportunity!.ClosedAt == null || x.Opportunity.ClosedAt < end); }
        return q;
    }

    public async Task<List<CompetitorStat>> StatsAsync(IQueryable<Opportunity> visible, DateTime? from, DateTime? to)
    {
        var ids = visible.Select(o => o.Id);
        var links = await InPeriod(_db.OpportunityCompetitors.Where(x => ids.Contains(x.OpportunityId)), from, to)
            .Select(x => new { x.CompetitorId, x.Opportunity!.Stage, x.Opportunity.Amount, x.Price, x.IsWinner }).ToListAsync();
        var comps = await _db.Competitors.AsNoTracking().OrderBy(c => c.Name).ToListAsync();
        return comps.Select(c =>
        {
            var l = links.Where(x => x.CompetitorId == c.Id).ToList();
            var priced = l.Where(x => x.Price > 0 && x.Amount > 0).ToList();
            return new CompetitorStat(c.Id, c.Name, c.IsActive, l.Count,
                l.Count(x => x.Stage != OpportunityStage.ClosedWon && x.Stage != OpportunityStage.ClosedLost),
                l.Count(x => x.Stage == OpportunityStage.ClosedWon), l.Count(x => x.Stage == OpportunityStage.ClosedLost), l.Count(x => x.IsWinner),
                l.Where(x => x.Stage == OpportunityStage.ClosedWon).Sum(x => x.Amount), l.Where(x => x.Stage == OpportunityStage.ClosedLost).Sum(x => x.Amount),
                priced.Count == 0 ? null : Math.Round(priced.Average(x => (x.Price!.Value - x.Amount) * 100m / x.Amount), 1));
        }).OrderByDescending(s => s.Deals).ThenBy(s => s.Name).ToList();
    }

    /// <summary>Lý do thua thường gặp khi đối thủ này thắng</summary>
    public async Task<List<(string Reason, int Count)>> LossReasonsAsync(IQueryable<Opportunity> visible, int competitorId) =>
        (await _db.OpportunityCompetitors.Where(x => x.CompetitorId == competitorId && x.IsWinner && visible.Select(o => o.Id).Contains(x.OpportunityId))
            .Select(x => x.Opportunity!.LostReason).ToListAsync())
        .Where(r => !string.IsNullOrWhiteSpace(r)).GroupBy(r => r!.Trim()).Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).Take(10).ToList();

    /// <summary>Thêm / cập nhật đối thủ trên cơ hội (tên mới thì tạo đối thủ mới trong danh mục)</summary>
    public async Task<string?> AddToOpportunityAsync(int opportunityId, int? competitorId, string? newName, decimal? price, string? notes, int userId)
    {
        Competitor? c = competitorId.HasValue ? await _db.Competitors.FindAsync(competitorId.Value) : null;
        if (c == null && !string.IsNullOrWhiteSpace(newName))
        {
            var name = newName.Trim();
            if (name.Length > 200) name = name[..200];
            c = await _db.Competitors.FirstOrDefaultAsync(x => x.Name == name);
            if (c == null) { c = new Competitor { Name = name, CreatedAt = DateTime.Now }; _db.Competitors.Add(c); await _db.SaveChangesAsync(); }
        }
        if (c == null) return I18n.T("Chọn đối thủ hoặc nhập tên đối thủ mới.");
        if (price < 0) return I18n.T("Giá không hợp lệ.");
        var link = await _db.OpportunityCompetitors.FirstOrDefaultAsync(x => x.OpportunityId == opportunityId && x.CompetitorId == c.Id);
        if (link == null) { link = new OpportunityCompetitor { OpportunityId = opportunityId, CompetitorId = c.Id, CreatedById = userId, CreatedAt = DateTime.Now }; _db.OpportunityCompetitors.Add(link); }
        link.Price = price > 0 ? Math.Round(price.Value, 0) : null;
        link.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim().Length > 500 ? notes.Trim()[..500] : notes.Trim();
        await _db.SaveChangesAsync();
        return null;
    }

    /// <summary>Ghi đối thủ thắng khi cơ hội thua (null = không rõ / không thua đối thủ); thắng cơ hội thì xoá cờ</summary>
    public async Task SetWinnerAsync(int opportunityId, int? competitorId, int userId)
    {
        var links = await _db.OpportunityCompetitors.Where(x => x.OpportunityId == opportunityId).ToListAsync();
        if (competitorId.HasValue && links.All(x => x.CompetitorId != competitorId) && await _db.Competitors.AnyAsync(c => c.Id == competitorId))
        {
            var add = new OpportunityCompetitor { OpportunityId = opportunityId, CompetitorId = competitorId.Value, CreatedById = userId, CreatedAt = DateTime.Now };
            _db.OpportunityCompetitors.Add(add); links.Add(add);
        }
        foreach (var l in links) l.IsWinner = l.CompetitorId == competitorId;
        await _db.SaveChangesAsync();
    }
}

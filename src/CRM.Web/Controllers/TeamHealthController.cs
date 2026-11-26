using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using CRM.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Controllers;

/// <summary>Chỉ số theo dõi chất lượng quy trình, dữ liệu và mức sử dụng CRM của đội ngũ quản lý.</summary>
[Authorize(Roles = AppRoles.ManagerGroup)]
public class TeamHealthController : CrmControllerBase
{
    private readonly BranchScope _branch;
    private readonly LeadAssignService _leadSettings;

    public TeamHealthController(CrmDbContext db, BranchScope branch, LeadAssignService leadSettings) : base(db)
    {
        _branch = branch;
        _leadSettings = leadSettings;
    }

    public async Task<IActionResult> Index()
    {
        var now = DateTime.Now;
        var since = now.AddDays(-30);
        var slaHours = Math.Clamp((await _leadSettings.SettingsAsync()).ResponseSlaHours, 1, 720);
        var users = await Db.UsersInScope.Where(u => u.IsActive && (u.Role == AppRoles.Sales || u.Role == AppRoles.Manager))
            .OrderBy(u => u.FullName).Select(u => new { u.Id, u.FullName }).ToListAsync();
        var userIds = users.Select(u => u.Id).ToList();

        var leads = InBranch(Db.Leads.AsNoTracking()).Where(l => l.CreatedAt >= since && l.Status != LeadStatus.Converted && l.Status != LeadStatus.Unqualified);
        var recentLeads = await leads.ToListAsync();
        var leadIds = recentLeads.Select(l => l.Id).ToList();
        var firstTouches = leadIds.Count == 0 ? new Dictionary<int, DateTime>()
            : (await InBranch(Db.Activities.AsNoTracking()).Where(a => a.LeadId != null && leadIds.Contains(a.LeadId.Value)
                    && a.Status == ActivityStatus.Completed && a.Type != ActivityType.Task)
                .GroupBy(a => a.LeadId!.Value)
                .Select(g => new { LeadId = g.Key, At = g.Min(a => a.CompletedAt ?? a.CreatedAt) }).ToListAsync())
                .ToDictionary(x => x.LeadId, x => x.At);

        var touchedOnTime = 0;
        var overdueUntouched = 0;
        foreach (var lead in recentLeads)
        {
            var deadline = lead.CreatedAt.AddHours(slaHours);
            if (firstTouches.TryGetValue(lead.Id, out var first))
            {
                if (first <= deadline) touchedOnTime++;
                else overdueUntouched++;
            }
            else if (deadline < now) overdueUntouched++;
        }

        var openLeads = InBranch(Db.Leads.AsNoTracking()).Where(l => l.Status != LeadStatus.Converted && l.Status != LeadStatus.Unqualified);
        var unassigned = await openLeads.CountAsync(l => l.OwnerId == null);
        var missingContact = await openLeads.CountAsync(l => l.Email == null || l.Email == "" || l.Phone == null || l.Phone == "");

        var opportunities = await InBranch(Db.Opportunities.AsNoTracking())
            .Where(o => o.Stage != OpportunityStage.ClosedWon && o.Stage != OpportunityStage.ClosedLost).ToListAsync();
        var opportunityIds = opportunities.Select(o => o.Id).ToList();
        var opportunityActivities = opportunityIds.Count == 0 ? new List<(int OpportunityId, DateTime At, ActivityStatus Status)>()
            : (await InBranch(Db.Activities.AsNoTracking()).Where(a => a.OpportunityId != null && opportunityIds.Contains(a.OpportunityId.Value))
                .Select(a => new { OpportunityId = a.OpportunityId!.Value, At = a.Status == ActivityStatus.Completed ? a.CompletedAt ?? a.CreatedAt : a.DueDate, a.Status })
                .ToListAsync()).Select(a => (a.OpportunityId, a.At, a.Status)).ToList();
        var stale = 0;
        var missingNextStep = 0;
        foreach (var opportunity in opportunities)
        {
            var items = opportunityActivities.Where(a => a.OpportunityId == opportunity.Id).ToList();
            var lastTouch = items.Where(a => a.Status == ActivityStatus.Completed).Select(a => (DateTime?)a.At).Max();
            if ((lastTouch ?? opportunity.CreatedAt) < now.AddDays(-30)) stale++;
            if (!items.Any(a => a.Status == ActivityStatus.Planned && a.At >= now)) missingNextStep++;
        }
        var missingCloseDate = opportunities.Count(o => !o.ExpectedCloseDate.HasValue);

        // Activity signals are deliberately transparent: successful logins, audited changes and completed activities.
        var logins = await Db.LoginLogs.AsNoTracking().Where(l => l.Success && l.UserId != null && userIds.Contains(l.UserId.Value) && l.At >= since)
            .Select(l => new { UserId = l.UserId!.Value, l.At }).ToListAsync();
        var changes = await Db.AuditLogs.AsNoTracking().Where(a => a.UserId != null && userIds.Contains(a.UserId.Value) && a.At >= since)
            .Select(a => new { UserId = a.UserId!.Value, a.At }).ToListAsync();
        var completedByUser = await InBranch(Db.Activities.AsNoTracking()).Where(a => a.OwnerId != null && userIds.Contains(a.OwnerId.Value)
                && a.Status == ActivityStatus.Completed && (a.CompletedAt ?? a.CreatedAt) >= since)
            .GroupBy(a => a.OwnerId!.Value).Select(g => new { UserId = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.UserId, x => x.Count);
        var team = users.Select(u =>
        {
            var dates = logins.Where(x => x.UserId == u.Id).Select(x => x.At.Date)
                .Concat(changes.Where(x => x.UserId == u.Id).Select(x => x.At.Date)).Distinct().ToList();
            var lastLogin = logins.Where(x => x.UserId == u.Id).Select(x => (DateTime?)x.At).DefaultIfEmpty().Max();
            var lastChange = changes.Where(x => x.UserId == u.Id).Select(x => (DateTime?)x.At).DefaultIfEmpty().Max();
            return new TeamUsageRow(u.FullName, dates.Count, changes.Count(x => x.UserId == u.Id), completedByUser.GetValueOrDefault(u.Id),
                new[] { lastLogin, lastChange }.Where(x => x.HasValue).Max());
        }).ToList();

        var issues = new List<(string Label, int Count, string Url)>
        {
            (I18n.T("Lead chưa được phân công"), unassigned, "/Leads"),
            (I18n.T("Lead thiếu email hoặc số điện thoại"), missingContact, "/Leads"),
            (I18n.T("Cơ hội thiếu ngày dự kiến chốt"), missingCloseDate, "/Forecast"),
            (I18n.T("Cơ hội chưa có việc tiếp theo"), missingNextStep, "/Forecast"),
            (I18n.T("Cơ hội không có tương tác hoàn thành trong 30 ngày"), stale, "/Forecast")
        };

        return View(new TeamHealthModel(slaHours, recentLeads.Count, touchedOnTime, overdueUntouched, missingContact, unassigned,
            opportunities.Count, missingCloseDate, missingNextStep, stale, team, issues));
    }

    private IQueryable<T> InBranch<T>(IQueryable<T> query) where T : class, IBranchScoped =>
        _branch.Active ? query.Where(x => _branch.Ids.Contains(x.BranchId)) : query;
}

namespace CRM.Web.ViewModels;

public record TeamUsageRow(string Name, int ActiveDays, int Changes, int CompletedActivities, DateTime? LastActivity);

public record TeamHealthModel(int SlaHours, int NewLeads, int TouchedOnTime, int OverdueUntouched, int MissingContact,
    int UnassignedLeads, int OpenOpportunities, int MissingCloseDate, int MissingNextStep, int StaleOpportunities,
    IReadOnlyList<TeamUsageRow> Team, IReadOnlyList<(string Label, int Count, string Url)> DataIssues);

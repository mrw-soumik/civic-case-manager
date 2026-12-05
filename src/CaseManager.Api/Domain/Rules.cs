namespace CaseManager.Api.Domain;

/// <summary>Which department handles a category, and how fast it should be resolved.</summary>
public static class Routing
{
    public static readonly IReadOnlyDictionary<string, string> Departments = new Dictionary<string, string>
    {
        ["Pothole"] = "Public Works",
        ["Streetlight outage"] = "Public Works",
        ["Snow clearing"] = "Public Works",
        ["Missed garbage collection"] = "Waste Management",
        ["Illegal dumping"] = "Waste Management",
        ["Noise complaint"] = "Bylaw Enforcement",
        ["Parking complaint"] = "Bylaw Enforcement",
        ["Water main break"] = "Water and Wastewater",
    };

    public static bool IsKnownCategory(string category) => Departments.ContainsKey(category);

    public static string DepartmentFor(string category) => Departments[category];

    /// <summary>Service target from submission to resolution.</summary>
    public static TimeSpan TargetFor(Priority priority) => priority switch
    {
        Priority.Urgent => TimeSpan.FromHours(24),
        Priority.High => TimeSpan.FromDays(3),
        Priority.Normal => TimeSpan.FromDays(5),
        _ => TimeSpan.FromDays(10),
    };
}

/// <summary>Who may see a case: residents their own, agents their department, supervisors all.</summary>
public static class Access
{
    public static bool CanView(ServiceCase c, Actor actor) => actor.Role switch
    {
        Roles.Supervisor => true,
        Roles.Agent => c.Department == actor.Department,
        Roles.Resident => c.CreatedBy == actor.UserName,
        _ => false,
    };

    public static bool CanAssign(ServiceCase c, Actor actor) =>
        actor.Role == Roles.Supervisor && c.Status is CaseStatus.New or CaseStatus.Triaged or CaseStatus.InProgress;
}

public enum TransitionCheck { Allowed, InvalidFromState, NotAllowedForRole, NoteRequired }

/// <summary>
/// The case lifecycle. New becomes Triaged only through assignment (supervisor).
/// Agents move the cases assigned to them; supervisors can do every step.
/// </summary>
public static class Workflow
{
    private sealed record Rule(CaseStatus From, CaseStatus To, bool AgentMayDo, bool NoteRequired);

    private static readonly Rule[] Rules =
    [
        new(CaseStatus.Triaged, CaseStatus.InProgress, AgentMayDo: true, NoteRequired: false),
        new(CaseStatus.InProgress, CaseStatus.Resolved, AgentMayDo: true, NoteRequired: true),
        new(CaseStatus.New, CaseStatus.Rejected, AgentMayDo: false, NoteRequired: true),
        new(CaseStatus.Triaged, CaseStatus.Rejected, AgentMayDo: false, NoteRequired: true),
        new(CaseStatus.Resolved, CaseStatus.Closed, AgentMayDo: false, NoteRequired: false),
        new(CaseStatus.Resolved, CaseStatus.InProgress, AgentMayDo: false, NoteRequired: true),
    ];

    public static TransitionCheck Check(ServiceCase c, CaseStatus to, Actor actor, string? note)
    {
        var rule = Rules.FirstOrDefault(r => r.From == c.Status && r.To == to);
        if (rule is null) return TransitionCheck.InvalidFromState;
        if (!MayDo(rule, c, actor)) return TransitionCheck.NotAllowedForRole;
        if (rule.NoteRequired && string.IsNullOrWhiteSpace(note)) return TransitionCheck.NoteRequired;
        return TransitionCheck.Allowed;
    }

    public static IReadOnlyList<CaseStatus> AllowedFor(ServiceCase c, Actor actor) =>
        Rules.Where(r => r.From == c.Status && MayDo(r, c, actor)).Select(r => r.To).ToList();

    public static bool RequiresNote(CaseStatus from, CaseStatus to) =>
        Rules.Any(r => r.From == from && r.To == to && r.NoteRequired);

    private static bool MayDo(Rule rule, ServiceCase c, Actor actor) =>
        actor.Role == Roles.Supervisor
        || (actor.Role == Roles.Agent && rule.AgentMayDo && c.AssignedTo == actor.UserName);
}

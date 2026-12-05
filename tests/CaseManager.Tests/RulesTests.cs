using CaseManager.Api.Domain;

namespace CaseManager.Tests;

public class RulesTests
{
    private static readonly Actor Supervisor = new("supervisor.jordan", Roles.Supervisor, null);
    private static readonly Actor Priya = new("agent.priya", Roles.Agent, "Public Works");
    private static readonly Actor Sam = new("agent.sam", Roles.Agent, "Waste Management");
    private static readonly Actor Alex = new("resident.alex", Roles.Resident, null);

    private static ServiceCase Case(CaseStatus status, string? assignee = "agent.priya") => new()
    {
        Title = "Pothole",
        Description = "A deep pothole.",
        Category = "Pothole",
        Department = "Public Works",
        CreatedBy = "resident.alex",
        Status = status,
        AssignedTo = assignee,
    };

    [Theory]
    [InlineData("Pothole", "Public Works")]
    [InlineData("Missed garbage collection", "Waste Management")]
    [InlineData("Noise complaint", "Bylaw Enforcement")]
    [InlineData("Water main break", "Water and Wastewater")]
    public void Categories_route_to_their_department(string category, string department) =>
        Assert.Equal(department, Routing.DepartmentFor(category));

    [Theory]
    [InlineData(Priority.Urgent, 24)]
    [InlineData(Priority.High, 72)]
    [InlineData(Priority.Normal, 120)]
    [InlineData(Priority.Low, 240)]
    public void Service_targets_follow_priority(Priority priority, int hours) =>
        Assert.Equal(TimeSpan.FromHours(hours), Routing.TargetFor(priority));

    [Fact]
    public void Visibility_is_scoped_by_role()
    {
        var c = Case(CaseStatus.New);
        Assert.True(Access.CanView(c, Supervisor));
        Assert.True(Access.CanView(c, Priya));
        Assert.False(Access.CanView(c, Sam));
        Assert.True(Access.CanView(c, Alex));
        Assert.False(Access.CanView(c, new Actor("resident.casey", Roles.Resident, null)));
    }

    [Fact]
    public void Allowed_transitions_depend_on_role_and_assignment()
    {
        Assert.Equal([CaseStatus.InProgress, CaseStatus.Rejected], Workflow.AllowedFor(Case(CaseStatus.Triaged), Supervisor));
        Assert.Equal([CaseStatus.InProgress], Workflow.AllowedFor(Case(CaseStatus.Triaged), Priya));
        Assert.Empty(Workflow.AllowedFor(Case(CaseStatus.Triaged, assignee: "agent.other"), Priya));
        Assert.Empty(Workflow.AllowedFor(Case(CaseStatus.Triaged), Alex));
        Assert.Equal([CaseStatus.Closed, CaseStatus.InProgress], Workflow.AllowedFor(Case(CaseStatus.Resolved), Supervisor));
        Assert.Empty(Workflow.AllowedFor(Case(CaseStatus.Closed), Supervisor));
    }

    [Fact]
    public void Checks_explain_why_a_transition_is_refused()
    {
        Assert.Equal(TransitionCheck.InvalidFromState, Workflow.Check(Case(CaseStatus.Closed), CaseStatus.InProgress, Supervisor, null));
        Assert.Equal(TransitionCheck.NotAllowedForRole, Workflow.Check(Case(CaseStatus.Resolved), CaseStatus.Closed, Priya, null));
        Assert.Equal(TransitionCheck.NoteRequired, Workflow.Check(Case(CaseStatus.InProgress), CaseStatus.Resolved, Priya, " "));
        Assert.Equal(TransitionCheck.Allowed, Workflow.Check(Case(CaseStatus.InProgress), CaseStatus.Resolved, Priya, "Filled."));
    }

    [Fact]
    public void Overdue_means_open_and_past_the_target()
    {
        var c = Case(CaseStatus.InProgress);
        c.DueAt = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.True(c.IsOverdue(c.DueAt.AddMinutes(1)));
        c.Status = CaseStatus.Resolved;
        Assert.False(c.IsOverdue(c.DueAt.AddDays(10)));
    }
}

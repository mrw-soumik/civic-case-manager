using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CaseManager.Api.Domain;
using CaseManager.Api.Endpoints;

namespace CaseManager.Tests;

public class ApiTests
{
    private static async Task<CaseDetail> Submit(HttpClient client, string category = "Pothole",
        string title = "Deep pothole by the bus stop", Priority? priority = null)
    {
        var res = await client.PostJson("/api/cases", new
        {
            title,
            description = "About 30 cm wide and getting deeper after the rain.",
            category,
            location = "Elm Crescent",
            priority,
        });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return await res.Read<CaseDetail>();
    }

    private static async Task<CaseDetail> Assign(HttpClient supervisor, CaseDetail c, string agent)
    {
        var res = await supervisor.PostJson($"/api/cases/{c.Id}/assignment", new { assignee = agent, version = c.Version });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Read<CaseDetail>();
    }

    private static Task<HttpResponseMessage> Move(HttpClient client, CaseDetail c, CaseStatus to, string? note = null) =>
        client.PostJson($"/api/cases/{c.Id}/transitions", new { to, note, version = c.Version });

    private static async Task<JsonElement> Problem(HttpResponseMessage res) =>
        (await res.Content.ReadFromJsonAsync<JsonElement>());

    [Fact]
    public async Task Health_is_public_but_cases_need_a_token()
    {
        await using var api = new ApiFactory();
        var anonymous = api.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/cases")).StatusCode);
    }

    [Fact]
    public async Task Sign_in_issues_a_working_token_and_rejects_wrong_passwords()
    {
        await using var api = new ApiFactory();
        var client = api.CreateClient();
        var bad = await client.PostJson("/api/auth/token", new { userName = "agent.priya", password = "nope" });
        Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);

        var ok = await client.PostJson("/api/auth/token", new { userName = "agent.priya", password = "test-password" });
        var token = await ok.Read<TokenResponse>();
        Assert.Equal("Agent", token.User.Role);
        client.DefaultRequestHeaders.Authorization = new("Bearer", token.AccessToken);
        var me = await (await client.GetAsync("/api/auth/me")).Read<UserInfo>();
        Assert.Equal("Public Works", me.Department);
    }

    [Fact]
    public async Task Tokens_expire_after_their_lifetime()
    {
        await using var api = new ApiFactory();
        var priya = api.ClientFor("agent.priya");
        Assert.Equal(HttpStatusCode.OK, (await priya.GetAsync("/api/cases")).StatusCode);
        api.Clock.Advance(TimeSpan.FromHours(8) + TimeSpan.FromMinutes(2));
        Assert.Equal(HttpStatusCode.Unauthorized, (await priya.GetAsync("/api/cases")).StatusCode);
    }

    [Fact]
    public async Task Sign_in_attempts_are_rate_limited()
    {
        await using var api = new ApiFactory { LoginPerMinute = 2 };
        var client = api.CreateClient();
        var body = new { userName = "agent.priya", password = "nope" };
        await client.PostJson("/api/auth/token", body);
        await client.PostJson("/api/auth/token", body);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostJson("/api/auth/token", body)).StatusCode);
    }

    [Fact]
    public async Task A_resident_request_is_routed_given_a_target_and_logged()
    {
        await using var api = new ApiFactory();
        var c = await Submit(api.ClientFor("resident.alex"), priority: Priority.Urgent);

        Assert.Equal("Public Works", c.Department);
        Assert.Equal(Priority.Normal, c.Priority); // residents can't set priority
        Assert.Equal(CaseStatus.New, c.Status);
        Assert.Equal(api.Clock.Now.UtcDateTime.AddDays(5), c.DueAt);
        Assert.Equal("SR-2026-00001", c.Reference);
        var created = Assert.Single(c.Events);
        Assert.Equal((CaseEventType.Created, "resident.alex"), (created.Type, created.Actor));
        Assert.Empty(c.AllowedTransitions);
    }

    [Fact]
    public async Task Invalid_input_comes_back_as_validation_problems()
    {
        await using var api = new ApiFactory();
        var client = api.ClientFor("resident.alex");
        var res = await client.PostJson("/api/cases", new { title = "Hi", description = "short", category = "Pothole" });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var errors = (await Problem(res)).GetProperty("errors");
        Assert.True(errors.TryGetProperty("title", out _));
        Assert.True(errors.TryGetProperty("description", out _));

        res = await client.PostJson("/api/cases", new
        {
            title = "Something odd", description = "Not a real category at all.", category = "Alien landing",
        });
        Assert.True((await Problem(res)).GetProperty("errors").TryGetProperty("category", out _));
    }

    [Fact]
    public async Task Each_role_sees_only_its_own_scope()
    {
        await using var api = new ApiFactory();
        var c = await Submit(api.ClientFor("resident.alex"));

        Assert.Equal(HttpStatusCode.NotFound, (await api.ClientFor("resident.casey").GetAsync($"/api/cases/{c.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.ClientFor("agent.sam").GetAsync($"/api/cases/{c.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.ClientFor("agent.priya").GetAsync($"/api/cases/{c.Id}")).StatusCode);

        var caseyList = await (await api.ClientFor("resident.casey").GetAsync("/api/cases")).Read<Page<CaseSummary>>();
        Assert.Equal(0, caseyList.Total);
        var supervisorList = await (await api.ClientFor("supervisor.jordan").GetAsync("/api/cases")).Read<Page<CaseSummary>>();
        Assert.Equal(1, supervisorList.Total);
    }

    [Fact]
    public async Task A_case_moves_through_its_lifecycle_with_a_complete_audit_history()
    {
        await using var api = new ApiFactory();
        var supervisor = api.ClientFor("supervisor.jordan");
        var priya = api.ClientFor("agent.priya");
        var c = await Submit(api.ClientFor("resident.alex"));

        c = await Assign(supervisor, c, "agent.priya");
        Assert.Equal(CaseStatus.Triaged, c.Status);
        c = await (await priya.GetAsync($"/api/cases/{c.Id}")).Read<CaseDetail>();
        Assert.Equal([CaseStatus.InProgress], c.AllowedTransitions);

        api.Clock.Advance(TimeSpan.FromHours(4));
        c = await (await Move(priya, c, CaseStatus.InProgress)).Read<CaseDetail>();
        api.Clock.Advance(TimeSpan.FromHours(20));
        priya = api.ClientFor("agent.priya"); // tokens last 8 hours: sign in again
        supervisor = api.ClientFor("supervisor.jordan");
        c = await (await Move(priya, c, CaseStatus.Resolved, "Patched with hot asphalt.")).Read<CaseDetail>();
        Assert.Equal(api.Clock.Now.UtcDateTime, c.ResolvedAt);
        c = await (await supervisor.GetAsync($"/api/cases/{c.Id}")).Read<CaseDetail>();
        c = await (await Move(supervisor, c, CaseStatus.Closed)).Read<CaseDetail>();

        Assert.Equal(CaseStatus.Closed, c.Status);
        Assert.NotNull(c.ClosedAt);
        Assert.Equal(
            ["Created", "Assigned", "StatusChanged:Triaged", "StatusChanged:InProgress", "StatusChanged:Resolved", "StatusChanged:Closed"],
            c.Events.Select(e => e.Type == CaseEventType.StatusChanged ? $"StatusChanged:{e.ToStatus}" : e.Type.ToString()));
        Assert.Equal("Patched with hot asphalt.", c.Events.Single(e => e.ToStatus == CaseStatus.Resolved).Note);

        var report = await (await supervisor.GetAsync("/api/reports/summary")).Read<SummaryReport>();
        Assert.Equal(1, report.ByStatus["Closed"]);
        Assert.Equal(24.0, report.AverageResolutionHours);
    }

    [Fact]
    public async Task Roles_and_states_limit_what_can_happen()
    {
        await using var api = new ApiFactory();
        var supervisor = api.ClientFor("supervisor.jordan");
        var priya = api.ClientFor("agent.priya");
        var alex = api.ClientFor("resident.alex");
        var c = await Submit(alex);

        Assert.Equal(HttpStatusCode.Conflict, (await Move(priya, c, CaseStatus.InProgress)).StatusCode); // still New
        c = await Assign(supervisor, c, "agent.priya");
        Assert.Equal(HttpStatusCode.Forbidden, (await Move(alex, c, CaseStatus.InProgress)).StatusCode);
        c = await (await Move(priya, c, CaseStatus.InProgress)).Read<CaseDetail>();

        var noNote = await Move(priya, c, CaseStatus.Resolved);
        Assert.Equal(HttpStatusCode.BadRequest, noNote.StatusCode);
        Assert.True((await Problem(noNote)).GetProperty("errors").TryGetProperty("note", out _));

        c = await (await Move(priya, c, CaseStatus.Resolved, "Fixed.")).Read<CaseDetail>();
        Assert.Equal(HttpStatusCode.Forbidden, (await Move(priya, c, CaseStatus.Closed)).StatusCode);
    }

    [Fact]
    public async Task Assignment_is_for_supervisors_and_agents_of_the_right_department()
    {
        await using var api = new ApiFactory();
        var supervisor = api.ClientFor("supervisor.jordan");
        var c = await Submit(api.ClientFor("resident.alex"));

        var wrongDept = await supervisor.PostJson($"/api/cases/{c.Id}/assignment", new { assignee = "agent.sam", version = c.Version });
        Assert.Equal(HttpStatusCode.BadRequest, wrongDept.StatusCode);
        var byAgent = await api.ClientFor("agent.priya").PostJson($"/api/cases/{c.Id}/assignment",
            new { assignee = "agent.priya", version = c.Version });
        Assert.Equal(HttpStatusCode.Forbidden, byAgent.StatusCode);

        c = await (await Move(supervisor, c, CaseStatus.Rejected, "Duplicate of an open request.")).Read<CaseDetail>();
        var afterReject = await supervisor.PostJson($"/api/cases/{c.Id}/assignment", new { assignee = "agent.priya", version = c.Version });
        Assert.Equal(HttpStatusCode.Conflict, afterReject.StatusCode);
    }

    [Fact]
    public async Task A_stale_version_cannot_overwrite_someone_elses_change()
    {
        await using var api = new ApiFactory();
        var supervisor = api.ClientFor("supervisor.jordan");
        var stale = await Submit(api.ClientFor("resident.alex"));

        await Assign(supervisor, stale, "agent.priya");
        var res = await Move(supervisor, stale, CaseStatus.Rejected, "Out of scope.");
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("The case was changed by someone else", (await Problem(res)).GetProperty("title").GetString());
    }

    [Fact]
    public async Task Overdue_cases_are_flagged_filtered_and_reported()
    {
        await using var api = new ApiFactory();
        var supervisor = api.ClientFor("supervisor.jordan");
        var urgent = await Submit(supervisor, "Water main break", "Water coming up through the road", Priority.Urgent);
        await Submit(supervisor, "Noise complaint", "Late-night generator noise", Priority.Low);
        Assert.Equal(Priority.Urgent, urgent.Priority); // staff can set priority at intake

        api.Clock.Advance(TimeSpan.FromHours(25));
        supervisor = api.ClientFor("supervisor.jordan");
        var overdue = await (await supervisor.GetAsync("/api/cases?overdue=true")).Read<Page<CaseSummary>>();
        Assert.Equal(urgent.Id, Assert.Single(overdue.Items).Id);

        var report = await (await supervisor.GetAsync("/api/reports/summary")).Read<SummaryReport>();
        Assert.Equal((2, 2, 1), (report.Total, report.Open, report.Overdue));
        Assert.Equal(1, report.OpenByDepartment["Water and Wastewater"]);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.ClientFor("agent.morgan").GetAsync("/api/reports/summary")).StatusCode);
    }

    [Fact]
    public async Task Comments_append_to_the_history_of_visible_cases_only()
    {
        await using var api = new ApiFactory();
        var c = await Submit(api.ClientFor("resident.alex"));
        var res = await api.ClientFor("resident.alex").PostJson($"/api/cases/{c.Id}/comments", new { text = "It got bigger today." });
        var detail = await res.Read<CaseDetail>();
        Assert.Equal(CaseEventType.Comment, detail.Events[^1].Type);
        Assert.Equal(HttpStatusCode.NotFound,
            (await api.ClientFor("resident.casey").PostJson($"/api/cases/{c.Id}/comments", new { text = "Me too" })).StatusCode);
    }

    [Fact]
    public async Task Lists_page_and_search_by_title()
    {
        await using var api = new ApiFactory();
        var alex = api.ClientFor("resident.alex");
        await Submit(alex, title: "Pothole on Elm Crescent");
        await Submit(alex, "Streetlight outage", "Streetlight flickering at night");
        await Submit(alex, "Snow clearing", "Sidewalk on Elm not plowed");

        var page = await (await alex.GetAsync("/api/cases?pageSize=2")).Read<Page<CaseSummary>>();
        Assert.Equal((3, 2), (page.Total, page.Items.Count));
        var elm = await (await alex.GetAsync("/api/cases?q=elm")).Read<Page<CaseSummary>>();
        Assert.Equal(2, elm.Total);
        Assert.Equal(HttpStatusCode.BadRequest, (await alex.GetAsync("/api/cases?pageSize=500")).StatusCode);
    }
}

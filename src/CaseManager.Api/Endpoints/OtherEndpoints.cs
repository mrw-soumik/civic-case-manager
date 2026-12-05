using System.Security.Claims;
using CaseManager.Api.Auth;
using CaseManager.Api.Data;
using CaseManager.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CaseManager.Api.Endpoints;

public static class Policies
{
    public const string Supervisor = "Supervisor";
    public const string Login = "login";
}

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app, bool demoLoginEnabled)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Auth");
        auth.MapGet("/me", (ClaimsPrincipal user, UserDirectory directory) =>
            directory.Find(user.ToActor().UserName) is { } u ? Results.Ok(ToInfo(u)) : Results.Unauthorized())
            .RequireAuthorization();

        if (!demoLoginEnabled) return; // production signs in through the identity provider instead

        auth.MapGet("/demo-users", () => UserDirectory.Users.Select(ToInfo));
        auth.MapPost("/token", (TokenRequest req, UserDirectory directory, TokenService tokens,
                IOptions<DemoLoginOptions> demo) =>
            {
                var user = directory.Find(req.UserName ?? "");
                if (user is null || !demo.Value.PasswordMatches(req.Password ?? ""))
                    return Results.Problem(statusCode: 401, title: "Wrong user name or password");
                var (token, expires) = tokens.Issue(user);
                return Results.Ok(new TokenResponse(token, expires, ToInfo(user)));
            })
            .RequireRateLimiting(Policies.Login);
    }

    private static UserInfo ToInfo(DirectoryUser u) => new(u.UserName, u.DisplayName, u.Role, u.Department);
}

public static class ReportEndpoints
{
    public static void MapReportEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/reports/summary", async (CaseDbContext db, TimeProvider clock) =>
            {
                var now = clock.GetUtcNow().UtcDateTime;
                var byStatus = await db.Cases.GroupBy(c => c.Status)
                    .Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
                var openByDepartment = await db.Cases.Where(c => c.Status != CaseStatus.Resolved
                        && c.Status != CaseStatus.Closed && c.Status != CaseStatus.Rejected)
                    .GroupBy(c => c.Department).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
                var overdue = await db.Cases.CountAsync(CaseEndpoints.OpenAndOverdue(now));
                // Date arithmetic differs between SQL Server and SQLite, so average in memory over two columns.
                var resolved = await db.Cases.Where(c => c.ResolvedAt != null)
                    .Select(c => new { c.CreatedAt, c.ResolvedAt }).ToListAsync();

                return new SummaryReport(
                    now,
                    byStatus.Sum(s => s.Count),
                    openByDepartment.Sum(d => d.Count),
                    overdue,
                    Enum.GetValues<CaseStatus>().ToDictionary(
                        s => s.ToString(), s => byStatus.FirstOrDefault(x => x.Key == s)?.Count ?? 0),
                    openByDepartment.OrderBy(d => d.Key).ToDictionary(d => d.Key, d => d.Count),
                    resolved.Count == 0 ? null
                        : Math.Round(resolved.Average(r => (r.ResolvedAt!.Value - r.CreatedAt).TotalHours), 1));
            })
            .RequireAuthorization(Policies.Supervisor)
            .WithTags("Reports");
    }
}

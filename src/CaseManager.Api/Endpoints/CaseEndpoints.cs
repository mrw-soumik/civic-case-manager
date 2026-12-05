using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;
using CaseManager.Api.Auth;
using CaseManager.Api.Data;
using CaseManager.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace CaseManager.Api.Endpoints;

public static class CaseEndpoints
{
    public static void MapCaseEndpoints(this IEndpointRouteBuilder app)
    {
        var cases = app.MapGroup("/api/cases").RequireAuthorization().WithTags("Cases");
        cases.MapGet("/", List);
        cases.MapPost("/", Create);
        cases.MapGet("/{id:int}", Get);
        cases.MapPost("/{id:int}/assignment", Assign).RequireAuthorization(Policies.Supervisor);
        cases.MapPost("/{id:int}/transitions", Transition);
        cases.MapPost("/{id:int}/comments", Comment);

        app.MapGet("/api/categories", () => Routing.Departments
                .Select(kv => new CategoryInfo(kv.Key, kv.Value)).OrderBy(c => c.Category))
            .RequireAuthorization().WithTags("Cases");
    }

    private static async Task<IResult> List(
        [AsParameters] CaseQuery q, ClaimsPrincipal user, CaseDbContext db, TimeProvider clock)
    {
        if (q.Page < 1 || q.PageSize is < 1 or > 100)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["page"] = ["page must be 1 or more, and pageSize between 1 and 100."],
            });

        var actor = user.ToActor();
        var now = clock.GetUtcNow().UtcDateTime;
        var query = Scope(db.Cases.AsNoTracking(), actor);
        if (q.Status is { } status) query = query.Where(c => c.Status == status);
        if (!string.IsNullOrWhiteSpace(q.Department)) query = query.Where(c => c.Department == q.Department);
        if (q.Overdue == true) query = query.Where(OpenAndOverdue(now));
        if (!string.IsNullOrWhiteSpace(q.Q)) query = query.Where(c => EF.Functions.Like(c.Title, LikePattern(q.Q), "\\"));

        var total = await query.CountAsync();
        var page = await query
            .OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id)
            .Skip((q.Page - 1) * q.PageSize).Take(q.PageSize)
            .ToListAsync();
        return Results.Ok(new Page<CaseSummary>(page.Select(c => ToSummary(c, now)).ToList(), total, q.Page, q.PageSize));
    }

    private static async Task<IResult> Create(
        CreateCaseRequest req, ClaimsPrincipal user, CaseDbContext db, TimeProvider clock)
    {
        if (Invalid(req) is { } problem) return problem;
        if (!Routing.IsKnownCategory(req.Category))
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["category"] = [$"Unknown category. Choose one of: {string.Join(", ", Routing.Departments.Keys)}."],
            });

        var actor = user.ToActor();
        var now = clock.GetUtcNow().UtcDateTime;
        // Residents can't set priority; staff can during intake.
        var priority = actor.Role == Roles.Resident ? Priority.Normal : req.Priority ?? Priority.Normal;
        var c = new ServiceCase
        {
            Title = req.Title.Trim(),
            Description = req.Description.Trim(),
            Category = req.Category,
            Department = Routing.DepartmentFor(req.Category),
            Location = string.IsNullOrWhiteSpace(req.Location) ? null : req.Location.Trim(),
            Priority = priority,
            CreatedBy = actor.UserName,
            CreatedAt = now,
            DueAt = now + Routing.TargetFor(priority),
        };
        c.Events.Add(Event(c, CaseEventType.Created, actor, now, toStatus: CaseStatus.New));
        db.Cases.Add(c);
        await db.SaveChangesAsync();
        return Results.Created($"/api/cases/{c.Id}", ToDetail(c, actor, now));
    }

    private static async Task<IResult> Get(int id, ClaimsPrincipal user, CaseDbContext db, TimeProvider clock)
    {
        var actor = user.ToActor();
        var c = await LoadVisible(db, id, actor, tracking: false);
        return c is null ? NotFound(id) : Results.Ok(ToDetail(c, actor, clock.GetUtcNow().UtcDateTime));
    }

    private static async Task<IResult> Assign(
        int id, AssignRequest req, ClaimsPrincipal user, CaseDbContext db, UserDirectory directory, TimeProvider clock)
    {
        if (Invalid(req) is { } problem) return problem;
        var actor = user.ToActor();
        var c = await LoadVisible(db, id, actor, tracking: true);
        if (c is null) return NotFound(id);
        if (!Access.CanAssign(c, actor))
            return Results.Problem(statusCode: 409, title: "Case can't be assigned in its current status",
                detail: $"The case is {c.Status}.");

        var assignee = directory.Find(req.Assignee);
        if (assignee is not { Role: Roles.Agent } || assignee.Department != c.Department)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["assignee"] = [$"Assign to an agent in {c.Department}."],
            });
        if (Stale(c, req.Version) is { } conflict) return conflict;

        var now = clock.GetUtcNow().UtcDateTime;
        c.AssignedTo = assignee.UserName;
        c.Events.Add(Event(c, CaseEventType.Assigned, actor, now, note: assignee.UserName));
        if (c.Status == CaseStatus.New)
        {
            c.Events.Add(Event(c, CaseEventType.StatusChanged, actor, now, CaseStatus.New, CaseStatus.Triaged));
            c.Status = CaseStatus.Triaged;
        }
        return await SaveOrConflict(db, c, req.Version, actor, now);
    }

    private static async Task<IResult> Transition(
        int id, TransitionRequest req, ClaimsPrincipal user, CaseDbContext db, TimeProvider clock)
    {
        if (Invalid(req) is { } problem) return problem;
        var actor = user.ToActor();
        var c = await LoadVisible(db, id, actor, tracking: true);
        if (c is null) return NotFound(id);

        switch (Workflow.Check(c, req.To, actor, req.Note))
        {
            case TransitionCheck.InvalidFromState:
                return Results.Problem(statusCode: 409, title: "Transition not allowed",
                    detail: $"A case that is {c.Status} can't move to {req.To}.");
            case TransitionCheck.NotAllowedForRole:
                return Results.Problem(statusCode: 403, title: "Not permitted",
                    detail: actor.Role == Roles.Agent
                        ? "Agents can move only the cases assigned to them, and can't close or reject cases."
                        : "Your role can't change a case's status.");
            case TransitionCheck.NoteRequired:
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["note"] = [$"A note is required to move a case to {req.To}."],
                });
        }
        if (Stale(c, req.Version) is { } conflict) return conflict;

        var now = clock.GetUtcNow().UtcDateTime;
        c.Events.Add(Event(c, CaseEventType.StatusChanged, actor, now, c.Status, req.To, req.Note?.Trim()));
        if (req.To == CaseStatus.Resolved) c.ResolvedAt = now;
        if (req.To == CaseStatus.Closed) c.ClosedAt = now;
        if (req.To == CaseStatus.InProgress && c.Status == CaseStatus.Resolved) c.ResolvedAt = null; // reopened
        c.Status = req.To;
        return await SaveOrConflict(db, c, req.Version, actor, now);
    }

    private static async Task<IResult> Comment(
        int id, CommentRequest req, ClaimsPrincipal user, CaseDbContext db, TimeProvider clock)
    {
        if (Invalid(req) is { } problem) return problem;
        var actor = user.ToActor();
        var c = await LoadVisible(db, id, actor, tracking: true);
        if (c is null) return NotFound(id);
        var now = clock.GetUtcNow().UtcDateTime;
        // Comments only append to the history, so they don't need the concurrency token.
        db.CaseEvents.Add(Event(c, CaseEventType.Comment, actor, now, note: req.Text.Trim()));
        await db.SaveChangesAsync();
        return Results.Ok(ToDetail(c, actor, now));
    }

    // ----- helpers -----

    internal static IQueryable<ServiceCase> Scope(IQueryable<ServiceCase> cases, Actor actor) => actor.Role switch
    {
        Roles.Supervisor => cases,
        Roles.Agent => cases.Where(c => c.Department == actor.Department),
        Roles.Resident => cases.Where(c => c.CreatedBy == actor.UserName),
        _ => cases.Where(_ => false),
    };

    internal static System.Linq.Expressions.Expression<Func<ServiceCase, bool>> OpenAndOverdue(DateTime now) =>
        c => c.Status != CaseStatus.Resolved && c.Status != CaseStatus.Closed && c.Status != CaseStatus.Rejected
             && c.DueAt < now;

    /// <summary>Cases outside the caller's scope are reported as not found, so their existence isn't revealed.</summary>
    private static async Task<ServiceCase?> LoadVisible(CaseDbContext db, int id, Actor actor, bool tracking)
    {
        var query = tracking ? db.Cases : db.Cases.AsNoTracking();
        var c = await query.Include(x => x.Events).FirstOrDefaultAsync(x => x.Id == id);
        return c is not null && Access.CanView(c, actor) ? c : null;
    }

    private static IResult? Stale(ServiceCase c, Guid version) => version == Guid.Empty
        ? Results.ValidationProblem(new Dictionary<string, string[]> { ["version"] = ["version is required."] })
        : c.Version != version ? ConflictProblem() : null;

    private static async Task<IResult> SaveOrConflict(CaseDbContext db, ServiceCase c, Guid expected, Actor actor, DateTime now)
    {
        db.Entry(c).Property(x => x.Version).OriginalValue = expected;
        c.Version = Guid.NewGuid();
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return ConflictProblem();
        }
        return Results.Ok(ToDetail(c, actor, now));
    }

    private static IResult ConflictProblem() => Results.Problem(statusCode: 409, title: "The case was changed by someone else",
        detail: "Reload the case and try again.");

    private static IResult NotFound(int id) =>
        Results.Problem(statusCode: 404, title: "Case not found", detail: $"No case {id} that you can access.");

    private static IResult? Invalid<T>(T request) where T : notnull
    {
        var results = new List<ValidationResult>();
        if (Validator.TryValidateObject(request, new ValidationContext(request), results, validateAllProperties: true))
            return null;
        return Results.ValidationProblem(results
            .GroupBy(r => JsonNamingPolicy.CamelCase.ConvertName(r.MemberNames.FirstOrDefault() ?? "request"))
            .ToDictionary(g => g.Key, g => g.Select(r => r.ErrorMessage ?? "Invalid value.").ToArray()));
    }

    private static string LikePattern(string text) =>
        "%" + text.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[") + "%";

    private static CaseEvent Event(ServiceCase c, CaseEventType type, Actor actor, DateTime at,
        CaseStatus? fromStatus = null, CaseStatus? toStatus = null, string? note = null) => new()
    {
        CaseId = c.Id,
        Type = type,
        Actor = actor.UserName,
        FromStatus = fromStatus,
        ToStatus = toStatus,
        Note = note,
        At = at,
    };

    private static CaseSummary ToSummary(ServiceCase c, DateTime now) => new(
        c.Id, c.Reference, c.Title, c.Category, c.Department, c.Priority, c.Status, c.AssignedTo,
        c.CreatedAt, c.DueAt, c.IsOverdue(now));

    internal static CaseDetail ToDetail(ServiceCase c, Actor actor, DateTime now) => new(
        c.Id, c.Reference, c.Title, c.Description, c.Category, c.Department, c.Location, c.Priority, c.Status,
        c.CreatedBy, c.AssignedTo, c.CreatedAt, c.DueAt, c.ResolvedAt, c.ClosedAt, c.IsOverdue(now), c.Version,
        Workflow.AllowedFor(c, actor), Access.CanAssign(c, actor),
        c.Events.OrderBy(e => e.At).ThenBy(e => e.Id)
            .Select(e => new CaseEventDto(e.Type, e.Actor, e.FromStatus, e.ToStatus, e.Note, e.At)).ToList());
}

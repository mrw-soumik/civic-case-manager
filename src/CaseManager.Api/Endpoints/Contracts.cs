using System.ComponentModel.DataAnnotations;
using CaseManager.Api.Domain;

namespace CaseManager.Api.Endpoints;

public sealed record TokenRequest([property: Required] string UserName, [property: Required] string Password);

public sealed record UserInfo(string UserName, string DisplayName, string Role, string? Department);

public sealed record TokenResponse(string AccessToken, DateTime ExpiresAt, UserInfo User);

public sealed record CreateCaseRequest(
    [property: Required, StringLength(120, MinimumLength = 5)] string Title,
    [property: Required, StringLength(2000, MinimumLength = 10)] string Description,
    [property: Required] string Category,
    [property: StringLength(200)] string? Location,
    Priority? Priority);

public sealed record AssignRequest([property: Required] string Assignee, Guid Version);

public sealed record TransitionRequest(CaseStatus To, [property: StringLength(2000)] string? Note, Guid Version);

public sealed record CommentRequest([property: Required, StringLength(2000, MinimumLength = 1)] string Text);

public sealed record CaseQuery(
    CaseStatus? Status,
    string? Department,
    bool? Overdue,
    string? Q,
    int Page = 1,
    int PageSize = 20);

public sealed record CaseSummary(
    int Id, string Reference, string Title, string Category, string Department, Priority Priority,
    CaseStatus Status, string? AssignedTo, DateTime CreatedAt, DateTime DueAt, bool Overdue);

public sealed record CaseEventDto(
    CaseEventType Type, string Actor, CaseStatus? FromStatus, CaseStatus? ToStatus, string? Note, DateTime At);

public sealed record CaseDetail(
    int Id, string Reference, string Title, string Description, string Category, string Department,
    string? Location, Priority Priority, CaseStatus Status, string CreatedBy, string? AssignedTo,
    DateTime CreatedAt, DateTime DueAt, DateTime? ResolvedAt, DateTime? ClosedAt, bool Overdue,
    Guid Version, IReadOnlyList<CaseStatus> AllowedTransitions, bool CanAssign,
    IReadOnlyList<CaseEventDto> Events);

public sealed record Page<T>(IReadOnlyList<T> Items, int Total, int PageNumber, int PageSize);

public sealed record CategoryInfo(string Category, string Department);

public sealed record SummaryReport(
    DateTime GeneratedAt, int Total, int Open, int Overdue,
    IReadOnlyDictionary<string, int> ByStatus, IReadOnlyDictionary<string, int> OpenByDepartment,
    double? AverageResolutionHours);

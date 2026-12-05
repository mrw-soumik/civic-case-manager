namespace CaseManager.Api.Domain;

public enum CaseStatus { New, Triaged, InProgress, Resolved, Closed, Rejected }

public enum Priority { Low, Normal, High, Urgent }

public enum CaseEventType { Created, Assigned, StatusChanged, Comment }

public static class Roles
{
    public const string Resident = "Resident";
    public const string Agent = "Agent";
    public const string Supervisor = "Supervisor";
}

/// <summary>The signed-in user, as the domain rules see them.</summary>
public sealed record Actor(string UserName, string Role, string? Department);

/// <summary>A resident's service request and its handling.</summary>
public class ServiceCase
{
    public int Id { get; set; }
    public required string Title { get; set; }
    public required string Description { get; set; }
    public required string Category { get; set; }
    public required string Department { get; set; }
    public string? Location { get; set; }
    public Priority Priority { get; set; } = Priority.Normal;
    public CaseStatus Status { get; set; } = CaseStatus.New;
    public required string CreatedBy { get; set; }
    public string? AssignedTo { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime DueAt { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public DateTime? ClosedAt { get; set; }

    /// <summary>Optimistic concurrency token: changes with every update.</summary>
    public Guid Version { get; set; } = Guid.NewGuid();

    public List<CaseEvent> Events { get; set; } = [];

    public string Reference => $"SR-{CreatedAt:yyyy}-{Id:D5}";

    public bool IsOpen => Status is not (CaseStatus.Resolved or CaseStatus.Closed or CaseStatus.Rejected);

    public bool IsOverdue(DateTime now) => IsOpen && now > DueAt;
}

/// <summary>One entry in a case's audit history. Never updated or deleted.</summary>
public class CaseEvent
{
    public long Id { get; set; }
    public int CaseId { get; set; }
    public CaseEventType Type { get; set; }
    public required string Actor { get; set; }
    public CaseStatus? FromStatus { get; set; }
    public CaseStatus? ToStatus { get; set; }
    public string? Note { get; set; }
    public DateTime At { get; set; }
}

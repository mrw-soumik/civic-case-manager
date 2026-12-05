using CaseManager.Api.Domain;

namespace CaseManager.Api.Data;

/// <summary>Synthetic demo cases (no real people or addresses), created relative to "now".</summary>
public static class SampleData
{
    public static void Seed(CaseDbContext db, DateTime now)
    {
        if (db.Cases.Any()) return;

        Add(db, now, -9, "Pothole on Elm Crescent near the school crossing", "Pothole", "Elm Crescent",
            "resident.alex", Priority.High, CaseStatus.Closed, "agent.priya");
        Add(db, now, -6, "Streetlight out for a week", "Streetlight outage", "Harbour View Road",
            "resident.casey", Priority.Normal, CaseStatus.Resolved, "agent.priya");
        Add(db, now, -4, "Recycling not picked up on collection day", "Missed garbage collection", "Birch Lane",
            "resident.alex", Priority.Normal, CaseStatus.InProgress, "agent.sam");
        Add(db, now, -7, "Mattress and tires dumped by the trail entrance", "Illegal dumping", "Riverside Trail",
            "resident.casey", Priority.High, CaseStatus.Triaged, "agent.sam");
        Add(db, now, -2, "Loud construction before 7 a.m.", "Noise complaint", "Maple Avenue",
            "resident.alex", Priority.Low, CaseStatus.New, null);
        Add(db, now, -1, "Water bubbling up through the road surface", "Water main break", "Cedar Street",
            "resident.casey", Priority.Urgent, CaseStatus.Triaged, "agent.morgan");
        Add(db, now, -3, "Sidewalk not cleared after the storm", "Snow clearing", "Ocean View Drive",
            "resident.alex", Priority.Normal, CaseStatus.New, null);
        Add(db, now, -5, "Car parked across a driveway every evening", "Parking complaint", "Hillcrest Road",
            "resident.casey", Priority.Low, CaseStatus.Rejected, null);
        db.SaveChanges();
    }

    private static void Add(CaseDbContext db, DateTime now, int daysAgo, string title, string category, string location,
        string resident, Priority priority, CaseStatus status, string? agent)
    {
        var created = now.AddDays(daysAgo);
        var c = new ServiceCase
        {
            Title = title,
            Description = $"{title}. Reported through the online form; synthetic demo data.",
            Category = category,
            Department = Routing.DepartmentFor(category),
            Location = location,
            Priority = priority,
            CreatedBy = resident,
            CreatedAt = created,
            DueAt = created + Routing.TargetFor(priority),
        };
        void Log(CaseEventType type, string actor, double hours, CaseStatus? from = null, CaseStatus? to = null,
            string? note = null) => c.Events.Add(new CaseEvent
        {
            Type = type, Actor = actor, FromStatus = from, ToStatus = to, Note = note, At = created.AddHours(hours),
        });

        Log(CaseEventType.Created, resident, 0, to: CaseStatus.New);
        if (status == CaseStatus.Rejected)
        {
            Log(CaseEventType.StatusChanged, "supervisor.jordan", 3, CaseStatus.New, CaseStatus.Rejected,
                "Private property matter; referred to the property owner.");
        }
        else if (status != CaseStatus.New && agent is not null)
        {
            c.AssignedTo = agent;
            Log(CaseEventType.Assigned, "supervisor.jordan", 2, note: agent);
            Log(CaseEventType.StatusChanged, "supervisor.jordan", 2, CaseStatus.New, CaseStatus.Triaged);
            if (status is CaseStatus.InProgress or CaseStatus.Resolved or CaseStatus.Closed)
                Log(CaseEventType.StatusChanged, agent, 20, CaseStatus.Triaged, CaseStatus.InProgress);
            if (status is CaseStatus.Resolved or CaseStatus.Closed)
            {
                Log(CaseEventType.StatusChanged, agent, 50, CaseStatus.InProgress, CaseStatus.Resolved,
                    "Repaired and inspected.");
                c.ResolvedAt = created.AddHours(50);
            }
            if (status == CaseStatus.Closed)
            {
                Log(CaseEventType.StatusChanged, "supervisor.jordan", 60, CaseStatus.Resolved, CaseStatus.Closed);
                c.ClosedAt = created.AddHours(60);
            }
        }
        c.Status = status;
        db.Cases.Add(c);
    }
}

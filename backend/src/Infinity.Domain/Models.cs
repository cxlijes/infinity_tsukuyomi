namespace Infinity.Domain;

public sealed class Service
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public int Position { get; init; }
    public bool Multiple { get; init; }
    public bool Available { get; set; }
    public List<Variant> Variants { get; } = [];
}

public sealed class Variant
{
    public required string ServiceId { get; init; }
    public required string Id { get; init; }
    public required string Name { get; init; }
    public int Position { get; init; }
    public bool Available { get; set; }
}

public sealed class StudioRequest
{
    public long Id { get; init; }
    public string GroupCode { get; init; } = "main";
    public Guid? AssignedManagerId { get; set; }
    public int Version { get; init; } = 1;
    public string Status { get; init; } = "new";
    public string Source { get; init; } = "web";
    public string ReplyVia { get; init; } = "phone";
    public required DateTimeOffset AcceptedAt { get; init; }
    public required string Intent { get; init; }
    public required string Phone { get; init; }
    public required string ConsentRevision { get; init; }
    public string? Name { get; init; }
    public string? VehicleText { get; init; }
    public string? Comment { get; init; }
    public string? ProjectId { get; init; }
    public string? ServiceId { get; init; }
    public string[] VariantIds { get; init; } = [];
    public required ContactTask FirstContact { get; init; }
    public required Submission Submission { get; init; }
    public List<RequestEvent> Events { get; init; } = [];
}

public sealed class ContactTask
{
    public long Id { get; init; }
    public long RequestId { get; init; }
    public string Kind { get; init; } = "first_contact";
    public string Status { get; init; } = "open";
    public required DateTimeOffset DueAt { get; init; }
}

public sealed class RequestEvent
{
    public long Id { get; init; }
    public long RequestId { get; init; }
    public required DateTimeOffset OccurredAt { get; init; }
    public required string Kind { get; init; }
}

// The receipt must survive catalog edits without exposing the original draft.
public sealed class Submission
{
    public long RequestId { get; init; }
    public required string AttemptHash { get; init; }
    public required string PayloadHash { get; init; }
    public required DateTimeOffset AcceptedAt { get; init; }
    public string? ServiceName { get; init; }
    public string[] VariantNames { get; init; } = [];
}

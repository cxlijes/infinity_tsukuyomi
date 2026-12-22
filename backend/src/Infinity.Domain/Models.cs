namespace Infinity.Domain;

public sealed class Service
{
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string Mode { get; set; } = "bookable";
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
    public bool IsTest { get; set; }
    public DateTimeOffset? RedactedAt { get; set; }
    public long? RestoresId { get; set; }
    public DateTimeOffset? ConsentWithdrawnAt { get; set; }
    public long Id { get; init; }
    public string GroupCode { get; init; } = "main";
    public Guid? AssignedManagerId { get; set; }
    public int Version { get; set; } = 1;
    public string Status { get; set; } = "new";
    public string? CloseOutcome { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public long? DuplicateOfId { get; set; }
    public Guid CustomerId { get; set; }
    public required Customer Customer { get; set; }
    public List<CustomerContact> Contacts { get; init; } = [];
    public Guid? VehicleId { get; set; }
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
    public List<ContactTask> Tasks { get; init; } = [];
    public required Submission Submission { get; init; }
    public List<RequestEvent> Events { get; init; } = [];
}

public sealed class ContactTask
{
    public DateTimeOffset? CreatedAt { get; init; }
    public Guid? AssignedManagerId { get; set; }
    public long Id { get; init; }
    public long RequestId { get; init; }
    public string Kind { get; init; } = "first_contact";
    public string Status { get; set; } = "open";
    public required DateTimeOffset DueAt { get; init; }
    public DateTimeOffset? NextAttemptAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
}

public sealed class RequestEvent
{
    public int? QuoteNumber { get; init; }
    public Guid? ActorId { get; init; }
    public int? Version { get; init; }
    public string? ResultStatus { get; init; }
    public string? KeyHash { get; init; }
    public string? PayloadHash { get; init; }
    public string? Outcome { get; init; }
    public string? Reason { get; init; }
    public Guid? RecipientId { get; init; }
    public DateTimeOffset? NextContactAt { get; init; }
    public RequestNote? Note { get; init; }
    public long Id { get; init; }
    public long RequestId { get; init; }
    public required DateTimeOffset OccurredAt { get; init; }
    public required string Kind { get; init; }
}

public sealed class RequestNote
{
    public long EventId { get; init; }
    public required string Text { get; init; }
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

namespace Infinity.Domain;

public sealed class ServiceRule
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string ServiceId { get; init; }
    public int Revision { get; init; }
    public DateTimeOffset EffectiveAt { get; init; }
    public required string Mode { get; init; }
    public required string[] ExcludedModels { get; init; }
    public Guid ActorId { get; init; }
}

public sealed class StudioDay
{
    public bool Covers(DateTimeOffset first, DateTimeOffset last)
    {
        var a = DateOnly.FromDateTime(first.DateTime);
        var b = DateOnly.FromDateTime(last.DateTime);
        if (Date < a || Date > b) return true;
        var left = a < Date ? 0 : first.Hour * 60 + first.Minute;
        var right = b > Date ? 1439 : last.Hour * 60 + last.Minute;
        for (var i = 0; i < Intervals.Length; i += 2)
            if (left >= Intervals[i] && right < Intervals[i + 1]) return true;
        return false;
    }
    public DateOnly Date { get; init; }
    public int Revision { get; init; }
    public required int[] Intervals { get; init; }
    public Guid ActorId { get; init; }
    public DateTimeOffset PublishedAt { get; init; }
}

public sealed class JobPhoto
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid PlanId { get; init; }
    public Guid UploadedBy { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset DeleteAt { get; init; }
    public required string Purpose { get; init; }
    public required string Basis { get; init; }
    public required string MediaType { get; init; }
    public required byte[] Data { get; init; }
}

public sealed class PhotoGrant
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid PhotoId { get; init; }
    public Guid ActorId { get; init; }
    public required string Channel { get; init; }
    public required string Evidence { get; init; }
    public DateTimeOffset GrantedAt { get; init; }
    public DateTimeOffset Until { get; init; }
    public DateTimeOffset? RevokedAt { get; set; }
}

public sealed class Delivery
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public long RequestId { get; init; }
    public Guid? PlanId { get; init; }
    public Guid? ContactId { get; init; }
    public required string Topic { get; init; }
    public required string Key { get; init; }
    public int Version { get; set; } = 1;
    public DateTimeOffset DueAt { get; set; }
    public DateTimeOffset? ExpiresAt { get; init; }
    public DateTimeOffset? AttemptedAt { get; set; }
    public int Attempts { get; set; }
    public string Status { get; set; } = "pending";
    public Guid? AttemptId { get; set; }
    public Guid? OperatorId { get; set; }
}

public sealed class MessageAttempt
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid DeliveryId { get; init; }
    public Guid EmployeeId { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; set; }
    public string? Outcome { get; set; }
}

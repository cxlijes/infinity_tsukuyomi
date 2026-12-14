using Infinity.Domain;
using Microsoft.AspNetCore.Identity;

namespace Infinity.Infrastructure;

public sealed class StaffUser : IdentityUser<Guid>
{
    public required StaffRole Role { get; set; }
    public required string GroupCode { get; set; }
    public bool Enabled { get; set; } = true;
}

public sealed class StaffSession
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid UserId { get; init; }
    public required DateTimeOffset ExpiresAt { get; init; }
}

public sealed class AccessEvent
{
    public long Id { get; init; }
    public required DateTimeOffset At { get; init; }
    public Guid? ActorId { get; init; }
    public string? ActorRole { get; init; }
    public required string Action { get; init; }
    public required bool Allowed { get; init; }
    public string? Target { get; init; }
    public string? Reason { get; init; }
    public string? Before { get; init; }
    public string? After { get; init; }
}

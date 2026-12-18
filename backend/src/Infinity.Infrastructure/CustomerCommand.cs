namespace Infinity.Infrastructure;

// Store only the acknowledgement. Replays never expose a previous customer's personal data.
public sealed class CustomerCommand
{
    public required string KeyHash { get; init; }
    public required string PayloadHash { get; init; }
    public long RequestId { get; init; }
    public int RequestVersion { get; init; }
    public Guid CustomerId { get; init; }
    public Guid? VehicleId { get; init; }
}

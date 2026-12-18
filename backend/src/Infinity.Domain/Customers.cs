using System.Text.RegularExpressions;

namespace Infinity.Domain;

public sealed class Customer
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string? Name { get; set; }
    public int Version { get; set; } = 1;
    public DateTimeOffset? RetiredAt { get; set; }
}

// The same number can be provided independently for different people and requests.
public sealed class CustomerContact
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid CustomerId { get; set; }
    public long RequestId { get; init; }
    public required string Phone { get; init; }
    public required DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? VerifiedAt { get; set; }
    public DateTimeOffset? UnreachableAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
}

public sealed class Vehicle
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Model { get; set; }
    public int? Year { get; set; }
    public string? DistinguishingFeatures { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class CustomerVehicle
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid CustomerId { get; init; }
    public Guid VehicleId { get; init; }
    public required DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? EndedAt { get; set; }
}

public static partial class PhoneNumber
{
    public static string? Normalize(string? input)
    {
        if (input is null || input.Length > 100) return null;
        var clean = Separators().Replace(input, "");
        if (!Valid().IsMatch(clean)) return null;
        return clean.StartsWith('+') ? clean : "+7" + clean[1..];
    }

    [GeneratedRegex(@"[\s()-]")]
    private static partial Regex Separators();

    [GeneratedRegex(@"^(?:(?:\+?7|8)[0-9]{10}|\+[1-689][0-9]{7,14})$")]
    private static partial Regex Valid();
}

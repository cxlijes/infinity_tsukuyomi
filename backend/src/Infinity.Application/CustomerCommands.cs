namespace Infinity.Application;

public interface ICustomerCommand
{
    int Version { get; }
}

public record TakeRequest(int Version) : ICustomerCommand;
public record EditCustomer(int Version, int CustomerVersion, string? Name, string? Phone,
    bool ContactConfirmed, string? Reason) : ICustomerCommand;
public record LinkCustomer(int Version, long SourceRequestId, Guid CustomerId,
    bool IdentityConfirmed) : ICustomerCommand;

public record AddVehicle(int Version, string? Model, int? Year, string? DistinguishingFeatures,
    bool AuthorityConfirmed) : ICustomerCommand;
public record EditVehicle(int Version, Guid VehicleId, int VehicleVersion,
    string? Model, int? Year, string? DistinguishingFeatures, string? Reason) : ICustomerCommand;
public record SelectVehicle(int Version, Guid? VehicleId) : ICustomerCommand;
public record LinkVehicle(int Version, long SourceRequestId, Guid VehicleId,
    bool AuthorityConfirmed) : ICustomerCommand;
public record EndVehicleLink(int Version, Guid VehicleId, string? Reason) : ICustomerCommand;
public record PhoneSearch(string? Phone);

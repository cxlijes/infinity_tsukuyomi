namespace Infinity.Domain;

public enum StaffRole { Director, Manager, Master }

public enum PhoneAccess { Denied, Masked, Full }

public static class RequestAccess
{
    public static PhoneAccess ForManager(Guid employee, string group, string requestGroup, Guid? assigned)
    {
        if (group != requestGroup) return PhoneAccess.Denied;
        if (assigned == null) return PhoneAccess.Masked;
        return assigned == employee ? PhoneAccess.Full : PhoneAccess.Denied;
    }
}

using System.Globalization;
using Infinity.Domain;

namespace Infinity.Application;

public record PublishShift(Guid MasterId, string? Bay, string? Equipment, string? StartsAt, string? EndsAt,
    int DurationMinutes, int StepMinutes, int SetupMinutes, int CleanupMinutes, string Purpose = "inspection",
    WorkStage[]? Stages = null, bool StorageApproved = false, Guid? ReplacesShiftId = null, bool Preview = false,
    Guid? ResumeShiftId = null);
public record BlockResource(string? Kind, string? Resource, string? StartsAt, string? EndsAt, string? Reason);

public interface IBookingCommand { int Version { get; } }

public record HoldSlot(int Version, Guid ShiftId, string? StartsAt, Guid? VisitId, int? VisitVersion,
    int? QuoteNumber = null, bool ResourcesChecked = false) : IBookingCommand;
public record ReleaseSlot(int Version, Guid HoldId) : IBookingCommand;
public record ReminderCall(int Version, Guid PlanId, int HoursBefore, string? CallResult) : IBookingCommand;
public record PlanCall(int Version, Guid PlanId, int HoursBefore, bool Skip, string? AgreedAt,
    bool ClientAgreed) : IBookingCommand;
public record ConfirmSlot(int Version, Guid? HoldId, Guid? ShiftId, string? StartsAt,
    string? Phone, bool ClientConfirmed, Guid? VisitId, int? VisitVersion,
    int? QuoteNumber = null, bool ResourcesChecked = false) : IBookingCommand;
public record CancelVisit(int Version, Guid VisitId, int VisitVersion, string? Reason, bool Confirmed) : IBookingCommand;
public record CheckAttendance(int Version, Guid VisitId, int VisitVersion,
    string? Decision, string? CallResult, bool AbsenceChecked, string? NextCheckAt) : IBookingCommand;
public record VisitFact(int Version, Guid VisitId, int VisitVersion, string? Fact, bool Confirmed,
    bool RecipientChecked = false, string? AbortReason = null) : IMasterCommand;

public sealed class StudioTime
{
    private readonly TimeZoneInfo? zone;
    public StudioTime(string? id)
    {
        if (id != null && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var found)) zone = found;
    }

    public string? Zone => zone?.Id;
    public DateTimeOffset Local(DateTimeOffset utc) => TimeZoneInfo.ConvertTime(utc, zone!);

    // At a clock change, use the first real instant of the studio's local day.
    public DateTimeOffset StartOfDay(DateOnly date)
    {
        var local = date.ToDateTime(TimeOnly.MinValue);
        while (zone!.IsInvalidTime(local)) local = local.AddMinutes(1);
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    public static DateTimeOffset? Parse(string? value)
    {
        if (value == null) return null;
        var normalized = value.EndsWith('Z') ? value[..^1] + "+00:00" : value;
        return DateTimeOffset.TryParseExact(normalized,
            ["yyyy-MM-dd'T'HH:mmzzz", "yyyy-MM-dd'T'HH:mm:sszzz", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz"],
            CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var time) &&
            time.Year is >= 2000 and < 9999 ? time : null;
    }
}

public record CalendarResult(int Status, object Body)
{
    public static CalendarResult Error(string code, int status = 422) => new(status, new Failure(code));
    public static CalendarResult Ok(object data) => new(200, data);
    public static CalendarResult Created(object data) => new(201, data);
}

public record Capacity(InspectionPlan[] Plans, ResourceBlock[] Blocks)
{
    public bool CanBook(InspectionSlot slot, DateTimeOffset now, Guid? original = null, Guid? hold = null) =>
        slot.Available(now, Plans, Blocks, original, hold);
}

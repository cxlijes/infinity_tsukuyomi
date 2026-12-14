namespace Infinity.Domain;

public sealed class ReplySchedule
{
    public required string TimeZone { get; init; }
    public required DayOfWeek[] Days { get; init; }
    public required TimeOnly Opens { get; init; }
    public required TimeOnly Closes { get; init; }

    public DateTimeOffset Deadline(DateTimeOffset accepted)
    {
        var local = TimeZoneInfo.ConvertTime(accepted, TimeZoneInfo.FindSystemTimeZoneById(TimeZone));
        var time = TimeOnly.FromDateTime(local.DateTime);
        var working = Days.Contains(local.DayOfWeek) && time >= Opens && time < Closes;
        return accepted.AddHours(working ? 1 : 24);
    }
}

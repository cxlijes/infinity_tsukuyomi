using Infinity.Domain;

namespace Infinity.Tests;

public class DeadlineTests
{
    [Theory]
    [InlineData("2026-12-14T03:59Z", 24)]
    [InlineData("2026-12-14T04:00Z", 1)]
    [InlineData("2026-12-14T12:50Z", 1)]
    [InlineData("2026-12-14T13:00Z", 24)]
    [InlineData("2026-12-15T05:30Z", 24)]
    public void DeadlineUsesLocalAcceptanceTime(string utc, int hours)
    {
        var schedule = new ReplySchedule
        {
            TimeZone = "Asia/Yekaterinburg", Days = [DayOfWeek.Monday],
            Opens = new(9, 0), Closes = new(18, 0)
        };
        var accepted = DateTimeOffset.Parse(utc);
        Assert.Equal(accepted.AddHours(hours), schedule.Deadline(accepted));
    }
}

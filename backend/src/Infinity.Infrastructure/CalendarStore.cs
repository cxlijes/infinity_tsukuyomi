using Infinity.Domain;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Infrastructure;

public sealed class CalendarCommand
{
    public required string KeyHash { get; init; }
    public required string PayloadHash { get; init; }
    public required int Status { get; init; }
    public required string Response { get; init; }
}

public static class CalendarStore
{
    public static void ConfigureCalendar(this ModelBuilder model)
    {
        model.Entity<CalendarCommand>().HasKey(c => c.KeyHash);
        var shifts = model.Entity<InspectionShift>();
        shifts.HasOne<StaffUser>().WithMany().HasForeignKey(s => s.MasterId).OnDelete(DeleteBehavior.Restrict);
        shifts.HasIndex(s => new { s.GroupCode, s.StartsAt });
        var plans = model.Entity<InspectionPlan>();
        plans.HasOne(p => p.Shift).WithMany().HasForeignKey(p => p.ShiftId).OnDelete(DeleteBehavior.Restrict);
        plans.HasOne<StudioRequest>().WithMany().HasForeignKey(p => p.RequestId).OnDelete(DeleteBehavior.Restrict);
        plans.HasOne<InspectionPlan>().WithMany().HasForeignKey(p => p.ReplacesId).OnDelete(DeleteBehavior.Restrict);
        plans.HasOne<CustomerContact>().WithMany().HasForeignKey(p => p.ConfirmedContactId).OnDelete(DeleteBehavior.Restrict);
        plans.HasIndex(p => new { p.BusyFrom, p.BusyUntil });
        plans.HasIndex(p => new { p.VisitId, p.VisitVersion }).IsUnique();
        plans.HasIndex(p => p.RequestId, "UX_CurrentInspection").IsUnique()
            .HasFilter("\"Status\" IN ('confirmed', 'arrived')");
        model.Entity<ResourceBlock>().HasIndex(b => b.StartsAt);
        var reminders = model.Entity<VisitReminder>();
        reminders.HasKey(r => new { r.PlanId, r.HoursBefore });
        reminders.HasOne<InspectionPlan>().WithMany().HasForeignKey(r => r.PlanId);
        reminders.HasIndex(r => r.DueAt).HasFilter("NOT \"Cancelled\"");
    }

    // One studio. Serialize only calendar writes, across all API processes.
    public static Task LockCalendar(this StudioDb db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(81102, 2)", ct);

    public static Task<bool> HasBooking(this StudioDb db, long id, DateTimeOffset now, CancellationToken ct) =>
        db.Plans.AnyAsync(p => p.RequestId == id && (p.Status == "confirmed" || p.Status == "arrived" ||
            (p.Status == "held" && p.ExpiresAt > now)), ct);
}

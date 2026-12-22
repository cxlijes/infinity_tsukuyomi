namespace Infinity.Domain;

// One approved combination of staff, bay and equipment for a dated shift.
public sealed class InspectionShift
{
    public Guid? ResumeShiftId { get; init; }
    public Guid? ReplacesShiftId { get; init; }
    public DateTimeOffset? RetiredAt { get; set; }
    public string? StageData { get; init; }
    public string Purpose { get; init; } = "inspection";
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid MasterId { get; init; }
    public required string GroupCode { get; init; }
    public required string Bay { get; init; }
    public string? Equipment { get; init; }
    public required DateTimeOffset StartsAt { get; init; }
    public required DateTimeOffset EndsAt { get; init; }
    public int DurationMinutes { get; init; }
    public int StepMinutes { get; init; }
    public int SetupMinutes { get; init; }
    public int CleanupMinutes { get; init; }

    public bool SharesResource(InspectionShift other) =>
        MasterId == other.MasterId || Bay == other.Bay || (Equipment != null && Equipment == other.Equipment);

    public IEnumerable<InspectionSlot> Slots()
    {
        if (StepMinutes <= 0 || DurationMinutes <= 0) yield break;
        for (var start = StartsAt.AddMinutes(SetupMinutes);
             start.AddMinutes(DurationMinutes + CleanupMinutes) <= EndsAt;
             start = start.AddMinutes(StepMinutes))
        {
            var end = start.AddMinutes(DurationMinutes);
            yield return new(this, start, end, start.AddMinutes(-SetupMinutes), end.AddMinutes(CleanupMinutes));
            if (ResumeShiftId != null) yield break;
        }
    }
}

public record InspectionSlot(InspectionShift Shift, DateTimeOffset Start, DateTimeOffset End,
    DateTimeOffset BusyFrom, DateTimeOffset BusyUntil)
{
    public bool Available(DateTimeOffset now, IEnumerable<InspectionPlan> plans,
        IEnumerable<ResourceBlock> blocks, Guid? originalPlanId = null, Guid? ownHoldId = null) =>
        BusyFrom > now && Fits(now, plans, blocks, originalPlanId, ownHoldId);

    public bool Fits(DateTimeOffset now, IEnumerable<InspectionPlan> plans,
        IEnumerable<ResourceBlock> blocks, Guid? originalPlanId, Guid? ownHoldId) =>
        BusyUntil <= Shift.EndsAt &&
        !Shift.Use(Start, BusyFrom, BusyUntil).Any(a => blocks.Any(a.Blocked) ||
            plans.Any(p => p.Id != originalPlanId && p.Id != ownHoldId && p.Occupies(now) &&
                p.Use(now).Any(a.Intersects)));
}

public sealed class ResourceBlock
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Kind { get; init; }
    public required string Resource { get; init; }
    public required DateTimeOffset StartsAt { get; init; }
    public required DateTimeOffset EndsAt { get; init; }
    public required string Reason { get; init; }

    public bool Overlaps(InspectionShift shift, DateTimeOffset from, DateTimeOffset until) =>
        from < EndsAt && StartsAt < until && Kind switch
        {
            "master" => Resource == shift.MasterId.ToString(),
            "bay" => Resource == shift.Bay,
            "equipment" => Resource == shift.Equipment,
            _ => false
        };
}

// A move creates a new plan for the same visit. Superseded plans remain in history.
public sealed class InspectionPlan
{
    public DateTimeOffset[]? StageStarts { get; set; }
    public DateTimeOffset? StopRequestedAt { get; set; }
    public string? StopReason { get; set; }
    public string? ReviewReason { get; set; }
    public int StageIndex { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public int? QuoteNumber { get; set; }
    public DateTimeOffset? AdmittedAt { get; set; }
    public string? AbortReason { get; set; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required long RequestId { get; init; }
    public Guid? VisitId { get; set; }
    public int VisitVersion { get; set; }
    public Guid? ReplacesId { get; init; }
    public Guid ShiftId { get; init; }
    public required InspectionShift Shift { get; init; }
    public required DateTimeOffset StartsAt { get; init; }
    public required DateTimeOffset EndsAt { get; init; }
    public required DateTimeOffset BusyFrom { get; init; }
    public required DateTimeOffset BusyUntil { get; set; }
    public DateTimeOffset? ExpiresAt { get; init; }
    public required string Status { get; set; }
    public bool AtRisk { get; set; }
    public DateTimeOffset? NextCheckAt { get; set; }
    public DateTimeOffset? ArrivedAt { get; set; }
    // The client is on site but could not be admitted for the full inspection.
    public bool AwaitingResolution => Status == "confirmed" && ArrivedAt != null;
    public bool CanChange(DateTimeOffset now) => Status == "confirmed" && (StartsAt > now || AwaitingResolution);
    public DateTimeOffset? FinishedAt { get; set; }
    public Guid? ConfirmedContactId { get; set; }
    public DateTimeOffset? ConfirmedAt { get; set; }
    public bool Occupies(DateTimeOffset now) =>
        Status is "confirmed" or "arrived" or "completed" || (Status == "held" && ExpiresAt > now);
}

public sealed class VisitReminder
{
    public DateTimeOffset? RescheduledAt { get; set; }
    public string? Outcome { get; set; }
    public Guid PlanId { get; init; }
    public int HoursBefore { get; init; }
    public DateTimeOffset DueAt { get; init; }
    public bool Cancelled { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

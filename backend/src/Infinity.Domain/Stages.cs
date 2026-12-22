using System.Text.Json;

namespace Infinity.Domain;

public record WorkStage(string Kind, int Minutes, string Bay, string? Equipment = null);
public record Allocation(string Kind, string Resource, DateTimeOffset From, DateTimeOffset Until)
{
    public bool Intersects(Allocation other) => Kind == other.Kind && Resource == other.Resource &&
        From < other.Until && other.From < Until;
    public bool Blocked(ResourceBlock b) => b.Kind == Kind && b.Resource == Resource &&
        From < b.EndsAt && b.StartsAt < Until;
}

public static class Stages
{
    public static WorkStage[] Steps(this InspectionShift s) => s.StageData == null
        ? [new("work", s.DurationMinutes, s.Bay, s.Equipment)]
        : JsonSerializer.Deserialize<WorkStage[]>(s.StageData)!;

    public static IEnumerable<Allocation> Use(this InspectionShift s, DateTimeOffset start,
        DateTimeOffset from, DateTimeOffset until, DateTimeOffset[]? actual = null, int? last = null)
    {
        if (from >= until) yield break;
        var steps = s.Steps();
        var cursor = start;
        for (var i = 0; i < steps.Length && (last == null || i <= last); i++)
        {
            var step = steps[i];
            var left = i == 0 ? from : cursor;
            cursor = actual != null && actual.Length > i+1 ? actual[i+1] : cursor.AddMinutes(step.Minutes);
            var right = i == last || i == steps.Length - 1 || cursor > until ? until : cursor;
            if (left >= right) yield break;
            yield return new("bay", step.Bay, left, right);
            if (step.Kind == "move" && i > 0 && steps[i-1].Bay != step.Bay)
                yield return new("bay", steps[i-1].Bay, left, right);
            if (step.Kind is "work" or "move") yield return new("master", s.MasterId.ToString(), left, right);
            // After a final unattended drying cycle the master returns for cleanup.
            if (step.Kind == "dry" && i == steps.Length - 1 && right > cursor)
                yield return new("master", s.MasterId.ToString(), cursor, right);
            if (step.Equipment != null) yield return new("equipment", step.Equipment, left, right);
        }
    }

    public static IEnumerable<Allocation> Use(this InspectionPlan p, DateTimeOffset now)
    {
        var start = p.StartedAt ?? p.StartsAt;
        foreach (var a in p.Shift.Use(start, p.BusyFrom, p.BusyUntil, p.StageStarts,
            p.Status == "completed" ? p.StageIndex : null)) yield return a;
        if (p.Status != "arrived") yield break;
        var steps = p.Shift.Steps();
        var end = (p.StageStarts?.LastOrDefault() ?? start).AddMinutes(steps[p.StageIndex].Minutes);
        if (p.StageIndex + 1 == steps.Length) end = p.BusyUntil;
        if (now < end) yield break;
        // Never assume a vehicle was moved or a master finished just because time elapsed.
        var current = steps[p.StageIndex];
        yield return new("bay", current.Bay, end, DateTimeOffset.MaxValue);
        if (current.Kind == "move" && p.StageIndex > 0)
            yield return new("bay", steps[p.StageIndex - 1].Bay, end, DateTimeOffset.MaxValue);
        if (current.Kind is "work" or "move" || current.Kind == "dry" && p.StageIndex == steps.Length - 1)
            yield return new("master", p.Shift.MasterId.ToString(), end, DateTimeOffset.MaxValue);
        if (current.Equipment != null) yield return new("equipment", current.Equipment, end, DateTimeOffset.MaxValue);
    }
}

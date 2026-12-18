using Infinity.Domain;

namespace Infinity.Application;

public record ResourceUsage(string Kind, string Resource, double AvailableMinutes, double PlannedMinutes,
    double ActualMinutes, double OutsidePlanMinutes, double OutsideActualMinutes)
{
    public double? PlannedShare => AvailableMinutes == 0 ? null : PlannedMinutes / AvailableMinutes;
    public double? ActualShare => AvailableMinutes == 0 ? null : ActualMinutes / AvailableMinutes;

    private record Edge(DateTimeOffset At, int Open, int Planned, int Actual);

    // Multiple combinations can represent the same bay. Sweep the union, counting each minute once.
    public static IEnumerable<ResourceUsage> Calculate(InspectionShift[] shifts, InspectionPlan[] plans,
        ResourceBlock[] blocks, DateTimeOffset from, DateTimeOffset until, DateTimeOffset now)
    {
        var resources = new Dictionary<(string Kind, string Id), List<Edge>>();
        void Add(InspectionShift shift, DateTimeOffset start, DateTimeOffset end, int open, int plan, int actual)
        {
            if (start < from) start = from;
            if (end > until) end = until;
            if (start >= end) return;
            void Append(string kind, string id)
            {
                if (!resources.TryGetValue((kind, id), out var edges)) resources[(kind, id)] = edges = [];
                edges.Add(new(start, open, plan, actual));
                edges.Add(new(end, -open, -plan, -actual));
            }
            Append("bay", shift.Bay);
            Append("master", shift.MasterId.ToString());
            if (shift.Equipment != null) Append("equipment", shift.Equipment);
        }

        foreach (var shift in shifts)
        {
            var start = shift.StartsAt;
            foreach (var block in blocks.Where(b => b.Overlaps(shift, shift.StartsAt, shift.EndsAt))
                         .OrderBy(b => b.StartsAt))
            {
                Add(shift, start, block.StartsAt, 1, 0, 0);
                if (block.EndsAt > start) start = block.EndsAt;
            }
            Add(shift, start, shift.EndsAt, 1, 0, 0);
        }
        foreach (var p in plans)
        {
            Add(p.Shift, p.BusyFrom, p.EndsAt.AddMinutes(p.Shift.CleanupMinutes), 0, 1, 0);
            if ((p.AdmittedAt ?? (p.Status is "arrived" or "completed" ? p.ArrivedAt : null)) is { } admitted)
                Add(p.Shift, admitted, p.FinishedAt == null || p.BusyUntil > now ? now : p.BusyUntil, 0, 0, 1);
        }

        foreach (var (key, edges) in resources.OrderBy(x => x.Key))
        {
            int open = 0, planned = 0, actual = 0;
            double capacity = 0, booked = 0, used = 0, outsidePlan = 0, outsideActual = 0;
            var last = from;
            foreach (var edge in edges.OrderBy(e => e.At))
            {
                var minutes = (edge.At - last).TotalMinutes;
                if (open > 0)
                {
                    capacity += minutes;
                    if (planned > 0) booked += minutes;
                    if (actual > 0) used += minutes;
                }
                else
                {
                    if (planned > 0) outsidePlan += minutes;
                    if (actual > 0) outsideActual += minutes;
                }
                open += edge.Open;
                planned += edge.Planned;
                actual += edge.Actual;
                last = edge.At;
            }
            yield return new(key.Kind, key.Id, capacity, booked, used, outsidePlan, outsideActual);
        }
    }
}

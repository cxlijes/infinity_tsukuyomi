using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Infinity.Application;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static Infinity.Application.CalendarResult;

namespace Infinity.Api.Staff;

internal sealed partial class CalendarOperations(StudioDb db, TimeProvider clock, StudioTime studio,
    CalendarQueries queries, AccessLog log, QuoteOperations quotes)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IResult> Execute(long? id, object input, HttpContext http, CancellationToken ct)
    {
        if (studio.Zone == null) return Results.Json(new Failure("CALENDAR_NOT_CONFIGURED"), statusCode: 503);
        var actor = http.User;
        var employee = actor.EmployeeId();
        var action = input.GetType().Name;
        var keys = http.Request.Headers["Idempotency-Key"];
        if (keys.Count != 1 || string.IsNullOrWhiteSpace(keys[0]) || keys[0]!.Length > 200)
            return Results.UnprocessableEntity(new Failure("KEY_REQUIRED"));
        var key = Hash($"{employee}:{id}:{action}:{keys[0]}");
        var hash = Hash(JsonSerializer.Serialize(input, input.GetType(), Json));
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockCalendar(ct);
        StudioRequest? request = null;
        if (id.HasValue)
        {
            request = await db.Requests.FromSql($"""SELECT * FROM "Requests" WHERE "Id" = {id.Value} FOR UPDATE""")
                .SingleOrDefaultAsync(ct);
            var allowed = request != null && request.GroupCode == actor.FindFirstValue("group") &&
                (input is IMasterCommand fact
                    ? await db.Plans.AnyAsync(p => p.RequestId == id && p.VisitId == fact.VisitId &&
                        p.Shift.MasterId == employee && p.Status != "replaced", ct)
                    : request.AssignedManagerId == employee);
            if (!allowed)
            {
                log.Add(actor, action, false, id.ToString(), "NOT_FOUND");
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return Results.NotFound(new Failure("NOT_FOUND"));
            }
        }

        var previous = await db.CalendarCommands.FindAsync([key], ct);
        if (previous != null)
            return previous.PayloadHash == hash
                ? Results.Content(previous.Response, "application/json", statusCode: previous.Status)
                : Results.Conflict(new Failure("IDEMPOTENCY_CONFLICT"));

        var now = Now();
        var result = input switch
        {
            PublishShift shift => await Publish(shift, now, ct),
            BlockResource block => await Block(block, now, ct),
            IMasterCommand command when request != null && command is not VisitFact =>
                await Technical(request, command, employee, now, ct),
            IBookingCommand command when request != null => await Apply(request, command, now, ct),
            _ => Error("INVALID_COMMAND")
        };

        var success = result.Status < 400;
        var before = request?.Version;
        if (success && request != null)
        {
            request.Version++;
            db.Events.Add(new RequestEvent
            {
                RequestId = request.Id, Kind = action, ActorId = employee, OccurredAt = now,
                Version = request.Version, ResultStatus = request.Status, Reason = input switch
                {
                    CancelVisit c => c.Reason,
                    CheckAttendance a => a.Decision,
                    VisitFact f => f.AbortReason ?? f.Fact,
                    WorkControl w => w.Passed == true ? "passed" : "defect",
                    RecordInspection i => i.Corrects == null ? "report" : "correction",
                    ReminderCall r => r.HoursBefore == 24 ? "reminder_24h" : "reminder_3h",
                    _ => null
                },
                Outcome = input switch
                {
                    CheckAttendance check => check.CallResult,
                    ReminderCall call => call.CallResult,
                    _ => null
                }
            });
        }

        var json = JsonSerializer.Serialize(result.Body, Json);
        db.CalendarCommands.Add(new CalendarCommand
        {
            KeyHash = key, PayloadHash = hash, Status = result.Status, Response = json
        });
        log.Add(actor, action, success, id?.ToString(), (result.Body as Failure)?.Code ??
            (input as BlockResource)?.Reason, before?.ToString(), request?.Version.ToString());
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Content(json, "application/json", statusCode: result.Status);
    }

    private async Task<CalendarResult> Publish(PublishShift input, DateTimeOffset now, CancellationToken ct)
    {
        var start = StudioTime.Parse(input.StartsAt);
        var end = StudioTime.Parse(input.EndsAt);
        var bay = ResourceCode(input.Bay);
        var equipment = ResourceCode(input.Equipment);
        if (input.Purpose is not ("inspection" or "work") ||
            start == null || end == null || end <= now || start >= end || end - start > TimeSpan.FromDays(1) ||
            start.Value.Ticks % TimeSpan.TicksPerMinute != 0 || end.Value.Ticks % TimeSpan.TicksPerMinute != 0 ||
            bay == null || (input.Equipment != null && equipment == null) ||
            input.DurationMinutes is < 1 or > 1440 || input.StepMinutes is < 1 or > 1440 ||
            input.SetupMinutes is < 0 or > 1440 || input.CleanupMinutes is < 0 or > 1440 ||
            (end.Value - start.Value).TotalMinutes < input.DurationMinutes + input.SetupMinutes + input.CleanupMinutes)
            return Error("INVALID_SHIFT");
        var master = await db.Users.AsNoTracking().SingleOrDefaultAsync(u =>
            u.Id == input.MasterId && u.Role == StaffRole.Master && u.Enabled, ct);
        if (master == null) return Error("INVALID_MASTER");
        if (await db.Shifts.AnyAsync(s => s.MasterId == master.Id && s.Bay == bay &&
            s.Equipment == equipment && s.Purpose == input.Purpose && s.StartsAt < end && s.EndsAt > start, ct))
            return Error("SHIFT_EXISTS", 409);

        var shift = new InspectionShift
        {
            MasterId = master.Id, GroupCode = master.GroupCode, Bay = bay, Equipment = equipment, Purpose = input.Purpose,
            StartsAt = start.Value, EndsAt = end.Value, DurationMinutes = input.DurationMinutes,
            StepMinutes = input.StepMinutes, SetupMinutes = input.SetupMinutes, CleanupMinutes = input.CleanupMinutes
        };
        db.Shifts.Add(shift);
        return Created(new { shiftId = shift.Id, zone = studio.Zone });
    }

    private async Task<CalendarResult> Block(BlockResource input, DateTimeOffset now, CancellationToken ct)
    {
        var start = StudioTime.Parse(input.StartsAt);
        var end = StudioTime.Parse(input.EndsAt);
        var resource = input.Kind == "master"
            ? (Guid.TryParse(input.Resource, out var guid) ? guid.ToString() : null)
            : ResourceCode(input.Resource);
        if (input.Kind is not ("master" or "bay" or "equipment") || resource == null ||
            input.Reason is not ("break" or "maintenance" or "failure" or "absence" or "overrun") ||
            start == null || end == null || start >= end || end <= now)
            return Error("INVALID_BLOCK");
        var block = new ResourceBlock
        {
            Kind = input.Kind, Resource = resource, Reason = input.Reason, StartsAt = start.Value, EndsAt = end.Value
        };
        var affected = await db.Plans.Include(p => p.Shift)
            .Where(p => p.BusyFrom < end && p.BusyUntil > start &&
                (p.Status == "confirmed" || p.Status == "arrived" || (p.Status == "held" && p.ExpiresAt > now)))
            .ToListAsync(ct);
        var released = 0;
        var risk = new List<Guid>();
        foreach (var plan in affected.Where(p => block.Overlaps(p.Shift, p.BusyFrom, p.BusyUntil)))
        {
            if (plan.Status == "held")
            {
                plan.Status = "released";
                released++;
            }
            else
            {
                plan.AtRisk = true;
                risk.Add(plan.VisitId!.Value);
            }
        }
        db.ResourceBlocks.Add(block);
        return Created(new { blockId = block.Id, released, atRiskVisits = risk });
    }

    private async Task<CalendarResult> Apply(StudioRequest request, IBookingCommand command,
        DateTimeOffset now, CancellationToken ct)
    {
        if (command.Version != request.Version) return Error("VERSION_CONFLICT", 409);
        if (request.Status != "in_progress") return Error("REQUEST_NOT_ACTIVE", 409);
        var plans = await db.Plans.Include(p => p.Shift).Where(p => p.RequestId == request.Id &&
            (p.Status == "held" || p.Status == "confirmed" || p.Status == "arrived")).ToListAsync(ct);
        foreach (var stale in plans.Where(p => p.Status == "held" && p.ExpiresAt <= now)) stale.Status = "expired";
        var hold = plans.SingleOrDefault(p => p.Status == "held");
        var visit = plans.SingleOrDefault(p => p.Status is "confirmed" or "arrived");
        switch (command)
        {
            case ReleaseSlot release:
                if (hold == null || hold.Id != release.HoldId) return Error("HOLD_INACTIVE", 410);
                hold.Status = "released";
                return Ok(new { version = request.Version + 1, holdId = hold.Id, hold.Status });
            case CancelVisit cancel:
                if (!Matches(visit, cancel.VisitId, cancel.VisitVersion)) return Error("VISIT_CONFLICT", 409);
                if (!visit!.CanChange(now)) return Error("VISIT_STARTED", 409);
                if (!cancel.Confirmed || cancel.Reason is not ("client_request" or "studio" or "resource_failure"))
                    return Error("CANCELLATION_REASON_REQUIRED");
                return await Cancel(request, visit, hold, "cancelled", ct);
            case ReminderCall call:
                if (visit?.Id != call.PlanId) return Error("VISIT_CONFLICT", 409);
                if (call.CallResult is not ("answered" or "no_answer")) return Error("CALL_REQUIRED");
                var due = await queries.DueCalls(now).SingleOrDefaultAsync(r =>
                    r.PlanId == call.PlanId && r.HoursBefore == call.HoursBefore, ct);
                if (due == null) return Error("REMINDER_NOT_DUE", 409);
                due.CompletedAt = now;
                return Ok(new { version = request.Version + 1, due.PlanId, due.HoursBefore, due.CompletedAt });
            case CheckAttendance check:
                if (!Matches(visit, check.VisitId, check.VisitVersion)) return Error("VISIT_CONFLICT", 409);
                if (visit!.Status != "confirmed" || visit.NextCheckAt == null || visit.NextCheckAt > now)
                    return Error("ATTENDANCE_NOT_DUE", 409);
                if (!check.AbsenceChecked || check.CallResult is not ("answered" or "no_answer"))
                    return Error("CALL_REQUIRED");
                if (check.Decision == "no_show") return await Cancel(request, visit, hold, "no_show", ct);
                if (check.Decision != "wait" || StudioTime.Parse(check.NextCheckAt) is not { } next || next <= now)
                    return Error("NEXT_CHECK_REQUIRED");
                visit.NextCheckAt = next;
                visit.VisitVersion++;
                return VisitResult(request, visit);
            case VisitFact fact:
                if (!Matches(visit, fact.VisitId, fact.VisitVersion)) return Error("VISIT_CONFLICT", 409);
                if (!fact.Confirmed) return Error("CONFIRMATION_REQUIRED");
                if (fact.Fact == "arrival" && visit!.Status == "confirmed")
                {
                    if (fact.AbortReason != null) return Error("INVALID_REASON");
                    if (now < visit.BusyFrom) return Error("TOO_EARLY", 409);
                    if (hold != null) hold.Status = "released";
                    var start = now > visit.StartsAt ? now : visit.StartsAt;
                    var end = start.AddMinutes(visit.Shift.DurationMinutes);
                    var actual = new InspectionSlot(visit.Shift, start, end, now,
                        end.AddMinutes(visit.Shift.CleanupMinutes));
                    var capacity = await queries.Load(now, actual.BusyUntil, now, ct);
                    visit.ArrivedAt ??= now;
                    if (actual.Fits(now, capacity.Plans, capacity.Blocks, visit.Id, hold?.Id))
                    {
                        visit.Status = "arrived";
                        visit.AdmittedAt = now;
                        visit.BusyUntil = actual.BusyUntil;
                        visit.AtRisk = false;
                    }
                    else
                    {
                        // Keep the arrival fact even when the studio cannot admit the car.
                        visit.AtRisk = true;
                    }
                    visit.NextCheckAt = null;
                    await CancelReminders(visit.Id, ct);
                }
                else if (fact.Fact == "released" && visit!.Status == "arrived")
                {
                    var refusal = await CheckRelease(visit, fact, now, ct);
                    if (refusal != null) return refusal;
                    visit.Status = "completed";
                    visit.FinishedAt = now;
                    visit.BusyUntil = now.AddMinutes(visit.Shift.CleanupMinutes);
                }
                else return Error("INVALID_VISIT_STATE", 409);
                visit.VisitVersion++;
                return VisitResult(request, visit);
            case HoldSlot pick:
                if (hold != null) return Error("HOLD_EXISTS", 409);
                return await Reserve(request, visit, null, pick.ShiftId, pick.StartsAt, pick.VisitId,
                    pick.VisitVersion, null, pick.QuoteNumber, pick.ResourcesChecked, ct);
            case ConfirmSlot book:
                if (book.HoldId != null && (hold == null || hold.Id != book.HoldId))
                    return Error("HOLD_INACTIVE", 410);
                if (book.HoldId == null && hold != null) return Error("HOLD_EXISTS", 409);
                if (book.HoldId != null && (book.ShiftId != null || book.StartsAt != null))
                    return Error("AMBIGUOUS_PLAN");
                if (!book.ClientConfirmed) return Error("CONFIRMATION_REQUIRED");
                var contact = await db.CustomerContacts.SingleOrDefaultAsync(c =>
                    c.RequestId == request.Id && c.EndedAt == null && c.UnreachableAt == null, ct);
                if (contact == null || contact.Phone != PhoneNumber.Normalize(book.Phone))
                    return Error("PHONE_CONFIRMATION_REQUIRED");
                return await Reserve(request, visit, hold, book.ShiftId, book.StartsAt, book.VisitId,
                    book.VisitVersion, contact, book.QuoteNumber, book.ResourcesChecked, ct);
            default:
                return Error("INVALID_COMMAND");
        }
    }

    private static bool Matches(InspectionPlan? plan, Guid id, int version) =>
        plan != null && plan.VisitId == id && plan.VisitVersion == version;

    private DateTimeOffset Now() => DateTimeOffset.FromUnixTimeMilliseconds(clock.GetUtcNow().ToUnixTimeMilliseconds());
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static string? ResourceCode(string? value) => value != null && Code().IsMatch(value) ? value.ToUpperInvariant() : null;
    [GeneratedRegex(@"\A[a-zA-Z0-9_-]{1,48}\z")]
    private static partial Regex Code();
}

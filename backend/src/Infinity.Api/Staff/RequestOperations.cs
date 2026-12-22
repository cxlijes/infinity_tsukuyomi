using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Infinity.Application;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Api.Staff;

internal sealed class RequestOperations(StudioDb db, AccessLog log, TimeProvider clock, QuoteOperations quotes,
    CalendarOperations calendar)
{
    public async Task<IResult> Execute(long id, IRequestChange command, HttpContext http, CancellationToken ct)
    {
        var actor = http.User;
        var director = actor.IsInRole(StaffSecurity.Director);
        var employee = actor.EmployeeId();
        var group = actor.FindFirstValue("group");
        var action = command.GetType().Name;
        var keys = http.Request.Headers["Idempotency-Key"];
        if (keys.Count != 1 || string.IsNullOrWhiteSpace(keys[0]) || keys[0]!.Length > 200)
            return Error(422, "KEY_REQUIRED");
        var key = Hash($"{employee}:{id}:{action}:{keys[0]}");
        var payload = Hash(JsonSerializer.Serialize(command, command.GetType()));
        var primaryId = (command as CloseRequest)?.DuplicateOfId ?? id;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (command is IQuoteChange or TransferRequest or RecordCall) await db.LockCalendar(ct);
        // Lock both records in the same order for concurrent duplicate decisions.
        var locked = await db.Requests.FromSql($"""
            SELECT * FROM "Requests" WHERE "Id" IN ({id}, {primaryId})
            AND ({director} OR "GroupCode" = {group}) ORDER BY "Id" FOR UPDATE
            """).ToListAsync(ct);
        var request = locked.SingleOrDefault(r => r.Id == id);

        async Task<IResult> Reject(int status, string code)
        {
            db.ChangeTracker.Clear();
            log.Add(actor, action, false, id.ToString(), code);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Error(status, code);
        }

        if (request == null) return await Reject(404, "NOT_FOUND");
        var previous = await db.Events.AsNoTracking().SingleOrDefaultAsync(e => e.KeyHash == key, ct);
        // A sender can recover only their own transfer acknowledgement, never the new owner's card.
        if (!director && request.AssignedManagerId != employee &&
            !(command is TransferRequest && previous?.ActorId == employee && previous.PayloadHash == payload))
            return await Reject(404, "NOT_FOUND");
        if (previous != null)
        {
            http.Response.Headers["X-Result-Current"] = request.Version == previous.Version ? "true" : "false";
            return previous.PayloadHash == payload ? Receipt(previous) : await Reject(409, "IDEMPOTENCY_CONFLICT");
        }
        if (command.Version != request.Version) return await Reject(409, "VERSION_CONFLICT");
        if (request.ConsentWithdrawnAt != null && command is RecordCall or AddNote or IssueQuote or DecideQuote)
            return await Reject(409, "CONSENT_WITHDRAWN");
        if (request.Status != "in_progress" && !(request.Status == "new" && director &&
            command is CloseRequest { Outcome: "duplicate" or "withdrawn" }))
            return await Reject(409, "REQUEST_NOT_ACTIVE");

        var task = await db.ContactTasks.SingleOrDefaultAsync(t => t.RequestId == id && t.Status == "open", ct);
        if (task == null || task.AssignedManagerId != request.AssignedManagerId)
            return await Reject(409, "TASK_STATE_CONFLICT");

        // PostgreSQL timestamps retain microseconds. Match the replay on the very first response.
        var timestamp = clock.GetUtcNow();
        var now = timestamp.AddTicks(-(timestamp.Ticks % TimeSpan.TicksPerMicrosecond));
        if (command is CloseRequest or RecordCall { CloseAs: not null } &&
            await db.HasBooking(id, now, ct))
            return await Reject(409, "ACTIVE_BOOKING");
        if (command is CloseRequest or RecordCall { CloseAs: not null } &&
            await db.HasQuote(id, now, ct))
            return await Reject(409, "ACTIVE_QUOTE");
        var before = Snapshot(request);
        string? reason = null;
        string? outcome = null;
        RequestNote? note = null;
        DateTimeOffset? next = null;
        Guid? recipient = null;
        int? quoteNumber = null;

        switch (command)
        {
            case IQuoteChange change:
                var result = await quotes.Apply(request, change, employee, now, calendar, ct);
                if (result.Error != null) return await Reject(result.Status, result.Error);
                quoteNumber = result.Quote!.Number;
                outcome = result.Quote.Status;
                break;
            case AddNote input:
                if (string.IsNullOrWhiteSpace(input.Text) || input.Text.Length > 2000 || input.Text.Contains('\0'))
                    return await Reject(422, "INVALID_NOTE");
                note = new RequestNote { Text = input.Text.Trim() };
                break;

            case TransferRequest input:
                if (input.Reason is not ("shift" or "workload" or "replacement" or "correction"))
                    return await Reject(422, "INVALID_REASON");
                if (input.ManagerId == request.AssignedManagerId) return await Reject(409, "ALREADY_ASSIGNED");
                var target = await db.Users.FromSql($"""
                    SELECT * FROM "AspNetUsers" WHERE "Id" = {input.ManagerId} FOR SHARE
                    """).AsNoTracking().SingleOrDefaultAsync(ct);
                if (target is not { Enabled: true, Role: StaffRole.Manager } || target.GroupCode != request.GroupCode)
                    return await Reject(422, "INVALID_RECIPIENT");
                request.AssignedManagerId = task.AssignedManagerId = recipient = target.Id;
                reason = input.Reason;
                break;

            case RecordCall input:
                var error = RequestWorkflow.CheckCall(input, now);
                if (error != null) return await Reject(422, error);
                var contact = await db.CustomerContacts.SingleAsync(c => c.RequestId == id && c.EndedAt == null, ct);
                if (contact.UnreachableAt != null) return await Reject(409, "CONTACT_UNAVAILABLE");
                outcome = input.Result;
                next = input.NextContactAt?.ToUniversalTime();
                if (input.Result != "answered")
                {
                    task.NextAttemptAt = next;
                    if (input.Result == "wrong_number")
                    {
                        contact.UnreachableAt = now;
                        contact.VerifiedAt = null;
                    }
                    break;
                }
                contact.VerifiedAt ??= now;
                RequestWorkflow.Finish(task, now, answered: true);
                if (input.CloseAs != null)
                {
                    reason = input.CloseAs;
                    RequestWorkflow.Close(request, reason, now);
                }
                else
                {
                    // Release the partial unique index on the open task within this transaction.
                    await db.SaveChangesAsync(ct);
                    db.ContactTasks.Add(new ContactTask
                    {
                        RequestId = id, Kind = "follow_up", AssignedManagerId = employee, DueAt = next!.Value, CreatedAt = now
                    });
                }
                break;

            case CloseRequest input:
                if (!input.Confirmed) return await Reject(422, "CONFIRMATION_REQUIRED");
                if (input.Outcome is not ("consultation" or "declined" or "withdrawn" or "no_contact" or "duplicate" or "completed") ||
                    (input.Outcome == "duplicate") != input.DuplicateOfId.HasValue)
                    return await Reject(422, "INVALID_OUTCOME");
                if (director ? input.Outcome is not ("duplicate" or "no_contact" or "withdrawn")
                             : input.Outcome is "duplicate" or "no_contact")
                    return await Reject(403, "ACCESS_DENIED");
                if (input.Outcome is "consultation" or "declined" && task.Kind == "first_contact")
                    return await Reject(409, "ANSWER_REQUIRED");
                if (input.Outcome == "no_contact" && task.NextAttemptAt == null)
                    return await Reject(409, "FAILED_CALL_REQUIRED");
                if (input.Outcome == "completed" && !await db.Quotes.AnyAsync(q =>
                    q.RequestId == id && q.Status == "fulfilled", ct))
                    return await Reject(409, "WORK_NOT_DELIVERED");
                if (input.Outcome == "duplicate")
                {
                    var primary = locked.SingleOrDefault(r => r.Id == primaryId);
                    if (primary == null || primary.Id == id || primary.GroupCode != request.GroupCode ||
                        primary.Status == "closed" || await db.Requests.AnyAsync(r => r.DuplicateOfId == id, ct))
                        return await Reject(409, "INVALID_PRIMARY_REQUEST");
                }
                outcome = input.Outcome;
                RequestWorkflow.Finish(task, now, answered: false);
                RequestWorkflow.Close(request, outcome, now, input.DuplicateOfId);
                break;

            default:
                return await Reject(422, "UNKNOWN_COMMAND");
        }

        request.Version++;
        var entry = new RequestEvent
        {
            RequestId = id, OccurredAt = now, ActorId = employee, Kind = action,
            Version = request.Version, ResultStatus = request.Status, KeyHash = key, PayloadHash = payload,
            Outcome = outcome, Reason = reason, NextContactAt = next, Note = note, RecipientId = recipient,
            QuoteNumber = quoteNumber
        };
        db.Events.Add(entry);
        log.Add(actor, action, true, id.ToString(), reason ?? outcome, before, Snapshot(request));
        await db.SaveChangesAsync(ct);
        if (command is IQuoteChange)
        {
            await db.Deliveries.Where(d => d.RequestId == id && d.Topic == nameof(IssueQuote) &&
                (d.Status == "pending" || d.Status == "retry"))
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, "obsolete"), ct);
            await DeliveryQueue.Enqueue(db, id, action, now, null, ct);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return Receipt(entry);
    }

    private static string Snapshot(StudioRequest r) => $"{r.Version}/{r.Status}/{r.AssignedManagerId}";
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static IResult Error(int status, string code) => Results.Json(new Failure(code), statusCode: status);
    private static IResult Receipt(RequestEvent e) =>
        e.QuoteNumber == null ? Results.Ok(new { e.RequestId, e.Version, status = e.ResultStatus, e.OccurredAt })
            : Results.Ok(new { e.RequestId, e.Version, e.QuoteNumber, status = e.Outcome, e.OccurredAt });
}

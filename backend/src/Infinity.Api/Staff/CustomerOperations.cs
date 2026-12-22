using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Infinity.Application;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Api.Staff;

internal sealed class CustomerOperations(StudioDb db, AccessLog log, TimeProvider clock)
{
    public async Task<IResult> Execute(long id, ICustomerCommand input, HttpContext http, CancellationToken ct)
    {
        var actor = http.User;
        var manager = actor.EmployeeId();
        var group = actor.FindFirstValue("group");
        var action = input.GetType().Name;
        var keys = http.Request.Headers["Idempotency-Key"];
        if (keys.Count != 1 || string.IsNullOrWhiteSpace(keys[0]) || keys[0]!.Length > 200)
            return Error(422, "KEY_REQUIRED");
        var key = Hash($"{manager}:{id}:{action}:{keys[0]}");
        var hash = Hash(JsonSerializer.Serialize(input, input.GetType()));
        var sourceId = input switch
        {
            LinkCustomer link => link.SourceRequestId,
            LinkVehicle link => link.SourceRequestId,
            _ => id
        };

        // Take locks in the same order even when two managers link in opposite directions.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (input is EditVehicle or TakeRequest or EditCustomer) await db.LockCalendar(ct);
        var requests = await db.Requests.FromSql($"""
            SELECT * FROM "Requests" WHERE "Id" IN ({id}, {sourceId}) AND "GroupCode" = {group}
            ORDER BY "Id" FOR UPDATE
            """).ToListAsync(ct);
        var request = requests.SingleOrDefault(r => r.Id == id);
        var source = requests.SingleOrDefault(r => r.Id == sourceId);

        async Task<IResult> Reject(int status, string code)
        {
            db.ChangeTracker.Clear();
            log.Add(actor, action, false, id.ToString(), code);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Error(status, code);
        }

        if (request == null || source == null) return await Reject(404, "NOT_FOUND");
        if (request.ConsentWithdrawnAt != null || source.ConsentWithdrawnAt != null)
            return await Reject(409, "CONSENT_WITHDRAWN");
        if (input is TakeRequest && request.AssignedManagerId is Guid owner && owner != manager)
            return await Reject(409, "ALREADY_ASSIGNED");
        if (input is not TakeRequest && (request.AssignedManagerId != manager || source.AssignedManagerId != manager))
            return await Reject(404, "NOT_FOUND");

        var previous = await db.CustomerCommands.FindAsync([key], ct);
        if (previous != null)
        {
            if (previous.PayloadHash != hash) return await Reject(409, "IDEMPOTENCY_CONFLICT");
            http.Response.Headers["X-Result-Current"] = previous.RequestVersion == request.Version ? "true" : "false";
            return Receipt(previous);
        }
        if (input.Version != request.Version) return await Reject(409, "VERSION_CONFLICT");
        if (input is not TakeRequest && request.Status != "in_progress")
            return await Reject(409, "REQUEST_NOT_ACTIVE");

        var now = clock.GetUtcNow();
        if ((input is LinkCustomer || (request.VehicleId != null &&
             input is AddVehicle or LinkVehicle or SelectVehicle or EditVehicle or EndVehicleLink)) &&
            await db.HasBooking(id, now, ct))
            return await Reject(409, "ACTIVE_BOOKING");
        if (input is LinkCustomer or AddVehicle or LinkVehicle or SelectVehicle or EditVehicle or EndVehicleLink &&
            await db.HasQuote(id, now, ct))
            return await Reject(409, "ACTIVE_QUOTE");
        var customers = await db.Customers.FromSql($"""
            SELECT * FROM "Customers" WHERE "Id" IN ({request.CustomerId}, {source.CustomerId})
            ORDER BY "Id" FOR UPDATE
            """).ToListAsync(ct);
        var customer = customers.Single(c => c.Id == request.CustomerId);
        if (customer.RetiredAt != null) return await Reject(409, "CUSTOMER_INACTIVE");
        string? reason = null;
        Guid? vehicleId = null;
        var before = Snapshot(request);

        switch (input)
        {
            case TakeRequest:
                if (!await db.Users.AnyAsync(u => u.Id == manager && u.Enabled &&
                    u.Role == StaffRole.Manager && u.GroupCode == group, ct)) return await Reject(403, "ACCESS_DENIED");
                if (request.Status != "new" || request.AssignedManagerId != null)
                    return await Reject(409, "ALREADY_ASSIGNED");
                var task = await db.ContactTasks.SingleAsync(t => t.RequestId == id && t.Kind == "first_contact", ct);
                if (task.Status != "open") return await Reject(409, "TASK_NOT_OPEN");
                request.AssignedManagerId = task.AssignedManagerId = manager;
                request.Status = "in_progress";
                break;

            case EditCustomer edit:
                if (edit.CustomerVersion != customer.Version) return await Reject(409, "VERSION_CONFLICT");
                var phone = PhoneNumber.Normalize(edit.Phone);
                if (phone == null || edit.Name?.Length > 120 || edit.Reason is not ("correction" or "customer_request"))
                    return await Reject(422, "INVALID_CUSTOMER");
                var contact = await ActiveContact(id, ct);
                var resetRetry = contact.Phone != phone || (edit.ContactConfirmed && contact.UnreachableAt != null);
                if (contact.Phone != phone)
                {
                    if (!edit.ContactConfirmed) return await Reject(422, "CONTACT_CONFIRMATION_REQUIRED");
                    // Flush the old period before inserting the next one under the partial unique index.
                    contact.EndedAt = now;
                    await db.SaveChangesAsync(ct);
                    db.CustomerContacts.Add(new CustomerContact
                    {
                        CustomerId = customer.Id, RequestId = id, Phone = phone, StartedAt = now, VerifiedAt = now
                    });
                }
                else if (edit.ContactConfirmed)
                {
                    contact.VerifiedAt = now;
                    contact.UnreachableAt = null;
                }
                customer.Name = Clean(edit.Name);
                if (resetRetry)
                {
                    var pending = await db.ContactTasks.SingleAsync(t => t.RequestId == id && t.Status == "open", ct);
                    pending.NextAttemptAt = null;
                }
                customer.Version++;
                reason = edit.Reason;
                break;

            case LinkCustomer link:
                if (!link.IdentityConfirmed || sourceId == id || source.CustomerId != link.CustomerId)
                    return await Reject(422, "IDENTITY_CONFIRMATION_REQUIRED");
                if (customer.Id == source.CustomerId || customer.Version != 1 || request.VehicleId != null ||
                    await db.Requests.AnyAsync(r => r.Id != id && r.CustomerId == customer.Id, ct) ||
                    await db.CustomerVehicles.AnyAsync(l => l.CustomerId == customer.Id, ct))
                    return await Reject(409, "CUSTOMER_ALREADY_MANAGED");
                var existing = customers.Single(c => c.Id == source.CustomerId);
                if (existing.RetiredAt != null) return await Reject(409, "CUSTOMER_INACTIVE");
                customer.RetiredAt = now;
                customer.Version++;
                request.Customer = existing;
                request.CustomerId = existing.Id;
                (await ActiveContact(id, ct)).CustomerId = existing.Id;
                existing.Version++;
                reason = "identity_confirmed";
                break;

            case AddVehicle add:
                if (!add.AuthorityConfirmed) return await Reject(422, "AUTHORITY_REQUIRED");
                if (!ValidVehicle(add.Model, add.Year, add.DistinguishingFeatures, now))
                    return await Reject(422, "INVALID_VEHICLE");
                var vehicle = new Vehicle
                {
                    Model = add.Model!.Trim(), Year = add.Year,
                    DistinguishingFeatures = Clean(add.DistinguishingFeatures)
                };
                db.Vehicles.Add(vehicle);
                vehicleId = vehicle.Id;
                Attach(request, vehicle.Id, now);
                reason = "authority_confirmed";
                break;

            case LinkVehicle link:
                if (!link.AuthorityConfirmed || sourceId == id || source.VehicleId != link.VehicleId)
                    return await Reject(422, "AUTHORITY_REQUIRED");
                if (await ActiveLink(source.CustomerId, link.VehicleId, ct) == null)
                    return await Reject(404, "NOT_FOUND");
                if (await ActiveLink(customer.Id, link.VehicleId, ct) != null)
                    return await Reject(409, "ALREADY_LINKED");
                Attach(request, link.VehicleId, now);
                vehicleId = link.VehicleId;
                reason = "authority_confirmed";
                break;

            case SelectVehicle selection:
                if (selection.VehicleId is Guid selected && await ActiveLink(customer.Id, selected, ct) == null)
                    return await Reject(404, "NOT_FOUND");
                vehicleId = request.VehicleId = selection.VehicleId;
                break;

            case EditVehicle edit:
                if (await ActiveLink(customer.Id, edit.VehicleId, ct) == null) return await Reject(404, "NOT_FOUND");
                // Other owners may have a pending inspection or accepted terms for this shared car.
                if (await db.Requests.AnyAsync(r => r.VehicleId == edit.VehicleId && r.Id != id &&
                    (db.Quotes.Any(q => q.RequestId == r.Id && (q.Status == "accepted" ||
                        q.Status == "offered" && q.ValidUntil > now)) ||
                     db.Plans.Any(p => p.RequestId == r.Id && (p.Status == "confirmed" || p.Status == "arrived" ||
                        p.Status == "held" && p.ExpiresAt > now))), ct))
                    return await Reject(409, "VEHICLE_IN_USE");
                if (!ValidVehicle(edit.Model, edit.Year, edit.DistinguishingFeatures, now) ||
                    edit.Reason is not ("correction" or "customer_request"))
                    return await Reject(422, "INVALID_VEHICLE");
                var current = await db.Vehicles.FromSql($"""
                    SELECT * FROM "Vehicles" WHERE "Id" = {edit.VehicleId} FOR UPDATE
                    """).SingleAsync(ct);
                if (current.Version != edit.VehicleVersion) return await Reject(409, "VERSION_CONFLICT");
                current.Model = edit.Model!.Trim();
                current.Year = edit.Year;
                current.DistinguishingFeatures = Clean(edit.DistinguishingFeatures);
                current.Version++;
                vehicleId = current.Id;
                reason = edit.Reason;
                break;

            case EndVehicleLink end:
                var active = await ActiveLink(customer.Id, end.VehicleId, ct);
                if (active == null) return await Reject(404, "NOT_FOUND");
                if (end.Reason is not ("sold" or "authority_revoked" or "correction"))
                    return await Reject(422, "INVALID_REASON");
                if (await db.Requests.AnyAsync(r => r.Id != id && r.CustomerId == customer.Id &&
                    r.VehicleId == end.VehicleId && r.Status != "closed", ct))
                    return await Reject(409, "VEHICLE_IN_USE");
                if (request.VehicleId == end.VehicleId) request.VehicleId = null;
                active.EndedAt = now;
                vehicleId = end.VehicleId;
                reason = end.Reason;
                break;

            default:
                return await Reject(422, "UNKNOWN_COMMAND");
        }

        request.Version++;
        var result = new CustomerCommand
        {
            RequestId = id, RequestVersion = request.Version, CustomerId = request.CustomerId,
            VehicleId = vehicleId, KeyHash = key, PayloadHash = hash
        };
        db.CustomerCommands.Add(result);
        db.Events.Add(new RequestEvent
        {
            RequestId = id, Kind = action, OccurredAt = now, ActorId = manager,
            Version = request.Version, ResultStatus = request.Status, Reason = reason
        });
        log.Add(actor, action, true, id.ToString(), reason, before, Snapshot(request));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Receipt(result);
    }

    private Task<CustomerContact> ActiveContact(long id, CancellationToken ct) =>
        db.CustomerContacts.SingleAsync(c => c.RequestId == id && c.EndedAt == null, ct);

    private Task<CustomerVehicle?> ActiveLink(Guid customer, Guid vehicle, CancellationToken ct) =>
        db.CustomerVehicles.SingleOrDefaultAsync(l => l.CustomerId == customer && l.VehicleId == vehicle &&
            l.EndedAt == null, ct);

    private void Attach(StudioRequest request, Guid vehicleId, DateTimeOffset now)
    {
        db.CustomerVehicles.Add(new CustomerVehicle
        {
            CustomerId = request.CustomerId, VehicleId = vehicleId, StartedAt = now
        });
        request.VehicleId = vehicleId;
    }

    private static bool ValidVehicle(string? model, int? year, string? features, DateTimeOffset now) =>
        !string.IsNullOrWhiteSpace(model) && model.Length <= 120 && features?.Length is not > 250 &&
        (year == null || year >= 1886 && year <= now.Year + 1);

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static string Snapshot(StudioRequest r) => $"{r.Version}/{r.CustomerId}/{r.VehicleId}/{r.AssignedManagerId}";
    private static IResult Error(int status, string code) => Results.Json(new Failure(code), statusCode: status);
    private static IResult Receipt(CustomerCommand c) =>
        Results.Ok(new { c.RequestId, version = c.RequestVersion, c.CustomerId, c.VehicleId });
}

using System.Security.Claims;
using Infinity.Application;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Api.Staff;

internal static class CustomerEndpoints
{
    public static void MapCustomers(this RouteGroupBuilder staff)
    {
        var managers = staff.MapGroup("").RequireAuthorization(p => p.RequireRole(StaffSecurity.Manager));
        managers.MapPost("/customers/search", Search);
        var requests = managers.MapGroup("/requests/{id:long}");
        requests.MapGet("/customer", ReadCustomer);
        requests.Command<TakeRequest>("POST", "/assignment");
        requests.Command<EditCustomer>("PUT", "/customer");
        requests.Command<LinkCustomer>("POST", "/customer/link");
        requests.Command<AddVehicle>("POST", "/vehicles");
        requests.Command<EditVehicle>("PUT", "/vehicles");
        requests.Command<SelectVehicle>("PUT", "/vehicle");
        requests.Command<LinkVehicle>("POST", "/vehicles/link");
        requests.Command<EndVehicleLink>("POST", "/vehicles/end");
    }

    private static void Command<T>(this RouteGroupBuilder group, string method, string path)
        where T : class, ICustomerCommand =>
        group.MapMethods(path, [method], (long id, [FromBody] T input, HttpContext http,
            CustomerOperations operations, CancellationToken ct) => operations.Execute(id, input, http, ct));

    private static async Task<IResult> Search(PhoneSearch search, ClaimsPrincipal actor,
        StudioDb db, AccessLog log, CancellationToken ct)
    {
        var phone = PhoneNumber.Normalize(search.Phone);
        if (phone == null) return Results.UnprocessableEntity(new Failure("INVALID_PHONE"));
        var group = actor.FindFirstValue("group");
        var manager = actor.EmployeeId();
        var rows = await db.Requests.Where(r => r.GroupCode == group && r.ConsentWithdrawnAt == null &&
                (r.AssignedManagerId == null && r.Status == "new" || r.AssignedManagerId == manager) &&
                r.Contacts.Any(c => c.EndedAt == null && c.UnreachableAt == null && c.Phone == phone))
            .OrderByDescending(r => r.Id).Take(20)
            .Select(r => new { requestId = r.Id, r.Version, r.Status, r.AcceptedAt, r.ServiceId,
                model = r.AssignedManagerId == manager ?
                    db.Vehicles.Where(v => v.Id == r.VehicleId).Select(v => v.Model).FirstOrDefault() : null })
            .ToListAsync(ct);
        log.Add(actor, "customer_search", true);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { maskedPhone = "••••" + phone[^2..], requests = rows });
    }

    private static async Task<IResult> ReadCustomer(long id, ClaimsPrincipal actor, StudioDb db,
        AccessLog log, CancellationToken ct)
    {
        var group = actor.FindFirstValue("group");
        var manager = actor.EmployeeId();
        var card = await db.Requests.AsNoTracking().Where(r => r.Id == id && r.GroupCode == group && r.ConsentWithdrawnAt == null &&
                r.AssignedManagerId == manager && r.Customer.RetiredAt == null)
            .Select(r => new
            {
                requestId = r.Id, r.Version, r.VehicleText, r.VehicleId,
                customer = new { r.Customer.Id, r.Customer.Name, r.Customer.Version },
                contact = r.Contacts.Where(c => c.EndedAt == null)
                    .Select(c => new { c.Phone, c.VerifiedAt, c.UnreachableAt }).Single(),
                vehicles = (from link in db.CustomerVehicles
                            join v in db.Vehicles on link.VehicleId equals v.Id
                            where link.CustomerId == r.CustomerId && link.EndedAt == null
                            orderby link.StartedAt, v.Id
                            select new { v.Id, v.Model, v.Year, v.DistinguishingFeatures, v.Version }).ToList()
            }).SingleOrDefaultAsync(ct);
        log.Add(actor, "customer_read", card != null, id.ToString());
        await db.SaveChangesAsync(ct);
        return card == null ? Results.NotFound(new Failure("NOT_FOUND")) : Results.Ok(card);
    }
}

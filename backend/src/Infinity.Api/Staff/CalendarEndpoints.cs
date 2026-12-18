using System.Security.Claims;
using Infinity.Application;
using Microsoft.AspNetCore.Mvc;

namespace Infinity.Api.Staff;

internal static class CalendarEndpoints
{
    public static void MapCalendar(this RouteGroupBuilder staff)
    {
        var calendar = staff.MapGroup("/calendar");
        calendar.MapGet("/", (DateOnly date, ClaimsPrincipal actor, CalendarQueries queries, CancellationToken ct) =>
            queries.Day(date, actor, ct));
        calendar.MapGet("/tasks", (ClaimsPrincipal actor, CalendarQueries queries, CancellationToken ct) =>
            queries.Tasks(actor, ct)).RequireAuthorization(p => p.RequireRole(StaffSecurity.Manager));
        var setup = calendar.MapGroup("").RequireAuthorization(p => p.RequireRole(StaffSecurity.Director));
        setup.MapPost("/shifts", (PublishShift input, HttpContext http, CalendarOperations service, CancellationToken ct) =>
            service.Execute(null, input, http, ct));
        setup.MapPost("/blocks", (BlockResource input, HttpContext http, CalendarOperations service, CancellationToken ct) =>
            service.Execute(null, input, http, ct));

        var requests = staff.MapGroup("/requests/{id:long}").RequireAuthorization(p => p.RequireRole(StaffSecurity.Manager));
        requests.MapGet("/slots", (long id, DateOnly date, ClaimsPrincipal actor, CalendarQueries queries,
            CancellationToken ct) => queries.Slots(id, date, actor, ct));
        requests.MapGet("/booking", (long id, ClaimsPrincipal actor, CalendarQueries queries, CancellationToken ct) =>
            queries.Booking(id, actor, ct));
        requests.Command<HoldSlot>("holds");
        requests.Command<ReleaseSlot>("holds/release");
        requests.Command<ConfirmSlot>("visits");
        requests.Command<CancelVisit>("visits/cancel");
        requests.Command<CheckAttendance>("visits/attendance");
        requests.Command<ReminderCall>("visits/reminders");
        staff.MapGroup("/requests/{id:long}").RequireAuthorization(p => p.RequireRole(nameof(Infinity.Domain.StaffRole.Master)))
            .Command<VisitFact>("visits/facts");
    }

    private static void Command<T>(this RouteGroupBuilder group, string path) where T : class, IBookingCommand =>
        group.MapPost("/" + path, (long id, [FromBody] T input, HttpContext http, CalendarOperations service,
            CancellationToken ct) => service.Execute(id, input, http, ct));
}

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
            queries.Calendar(date, false, actor, ct));
        calendar.MapGet("/week", (DateOnly date, ClaimsPrincipal actor, CalendarQueries queries, CancellationToken ct) =>
            queries.Calendar(date, true, actor, ct));
        calendar.MapGet("/tasks", (ClaimsPrincipal actor, CalendarQueries queries, CancellationToken ct) =>
            queries.Tasks(actor, ct)).RequireAuthorization(p => p.RequireRole(StaffSecurity.Manager));
        var setup = calendar.MapGroup("").RequireAuthorization(p => p.RequireRole(StaffSecurity.Director));
        setup.MapPost("/shifts", (PublishShift input, HttpContext http, CalendarOperations service, CancellationToken ct) =>
            service.Execute(null, input, http, ct));
        setup.MapPost("/blocks", (BlockResource input, HttpContext http, CalendarOperations service, CancellationToken ct) =>
            service.Execute(null, input, http, ct));

        var requests = staff.MapGroup("/requests/{id:long}").RequireAuthorization(p => p.RequireRole(StaffSecurity.Manager));
        requests.MapGet("/slots", (long id, DateOnly date, string? purpose, int? quoteNumber, ClaimsPrincipal actor,
            CalendarQueries queries, CancellationToken ct) =>
            queries.Slots(id, date, purpose ?? "inspection", quoteNumber, actor, ct));
        requests.MapGet("/booking", (long id, ClaimsPrincipal actor, CalendarQueries queries, CancellationToken ct) =>
            queries.Booking(id, actor, ct));
        requests.Command<HoldSlot>("holds");
        requests.Command<ReleaseSlot>("holds/release");
        requests.Command<ConfirmSlot>("visits");
        requests.Command<CancelVisit>("visits/cancel");
        requests.Command<StopWork>("visits/stop");
        requests.Command<CheckAttendance>("visits/attendance");
        requests.Command<ReminderCall>("visits/reminders");
        requests.Command<PlanCall>("visits/reminders/plan");
        var master = staff.MapGroup("/requests/{id:long}")
            .RequireAuthorization(p => p.RequireRole(nameof(Infinity.Domain.StaffRole.Master)));
        master.Command<VisitFact>("visits/facts");
        master.Command<StartVisit>("visits/start");
        master.Command<RecordInspection>("inspections");
        master.Command<WorkControl>("visits/control");
        master.Command<ReturnStopped>("visits/return");
        master.Command<AdvanceStage>("visits/stage");
        master.MapGet("/visits/{visitId:guid}", (long id, Guid visitId, ClaimsPrincipal actor, VisitQueries queries,
            CancellationToken ct) => queries.Technical(id, visitId, actor, ct));
    }

    private static void Command<T>(this RouteGroupBuilder group, string path) where T : class, IBookingCommand =>
        group.MapPost("/" + path, (long id, [FromBody] T input, HttpContext http, CalendarOperations service,
            CancellationToken ct) => service.Execute(id, input, http, ct));
}

using System.Text.Json;
using System.Text.Json.Serialization;
using Infinity.Api;
using Infinity.Api.Staff;
using Infinity.Application;
using Infinity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.AddStaffSecurity();
builder.Services.AddSingleton<Changes>();
builder.Services.AddHostedService<StudioMaintenance>();
builder.Services.AddScoped<CustomerOperations>();
builder.Services.AddScoped<RequestOperations>();
builder.Services.AddScoped<QuoteOperations>();
builder.Services.AddScoped<VisitQueries>();
builder.Services.AddScoped<RequestQueries>();
builder.Services.AddSingleton(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    return new StudioTime(config["Calendar:TimeZone"] ?? config["Intake:Schedule:TimeZone"]);
});
builder.Services.AddScoped<CalendarQueries>();
builder.Services.AddScoped<CalendarOperations>();
builder.Services.AddDbContext<StudioDb>(o => o.UseNpgsql(
    builder.Configuration.GetConnectionString("Studio") ??
    throw new InvalidOperationException("Set ConnectionStrings__Studio.")));
builder.Services.AddScoped<IRequestStore, RequestStore>();
builder.Services.AddScoped<Intake>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddDataProtection();
builder.Services.AddSingleton<WebSession>();
builder.Services.AddSingleton(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    var options = config.GetSection("Intake").Get<IntakeOptions>() ?? new();
    if (options.Open)
    {
        if (options.Schedule is not { Days.Length: > 0 } schedule || schedule.Opens >= schedule.Closes ||
            string.IsNullOrWhiteSpace(options.ConsentRevision))
            throw new InvalidOperationException("Open intake requires a consent revision and working hours.");
        _ = TimeZoneInfo.FindSystemTimeZoneById(schedule.TimeZone);
    }
    return options;
});
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
    o.SerializerOptions.PropertyNameCaseInsensitive = false;
    o.SerializerOptions.AllowDuplicateProperties = false;
});

var app = builder.Build();
if (args is ["--bootstrap-director"])
{
    await Bootstrap.Run(app);
    return;
}

app.Use(async (context, next) =>
{
    context.Response.Headers.CacheControl = "no-store";
    if (context.Request.Path.StartsWithSegments(StaffSecurity.Prefix))
    {
        var size = context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
        if (size is { IsReadOnly: false }) size.MaxRequestBodySize =
            context.Request.Path.StartsWithSegments(StaffSecurity.Prefix + "/photos/upload") ? PhotoEndpoints.Limit : 16384;
    }
    try { await next(); }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
    catch (BadHttpRequestException ex) when (!context.Response.HasStarted)
    {
        context.Response.StatusCode = ex.StatusCode;
        await context.Response.WriteAsJsonAsync(new Failure("BAD_REQUEST"));
    }
    catch (Exception ex) when (!context.Response.HasStarted)
    {
        app.Logger.LogError("Request failed: {Type}", ex.GetType().Name);
        context.Response.StatusCode = 503;
        await context.Response.WriteAsJsonAsync(new Failure("SERVICE_UNAVAILABLE"));
    }
});

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapStaff();

if (app.Environment.IsDevelopment())
{
    app.MapGet("/openapi/v1.yaml", () =>
        Results.File(Path.Combine(AppContext.BaseDirectory, "openapi.yaml"), "application/yaml"));
    app.MapScalarApiReference(options => options.WithOpenApiRoutePattern("/openapi/{documentName}.yaml"));
}

app.MapGet("/health", async (StudioDb db, CancellationToken ct) =>
    await db.Services.AnyAsync(ct) ? Results.Ok(new { status = "ok" }) : Results.StatusCode(503));

var api = app.MapGroup("/api/v1");
api.MapGet("/catalog", async (HttpContext http, WebSession session, IRequestStore store, CancellationToken ct) =>
{
    var services = StudioEndpoints.Services(await store.Catalog(ct));
    var revision = StudioEndpoints.Revision(services);
    session.Ensure(http);
    return Results.Ok(new { revision, services });
});

var web = api.MapGroup("/web");
web.AddEndpointFilter(async (context, next) =>
{
    var http = context.HttpContext;
    var keys = http.Request.Headers["Idempotency-Key"];
    if (keys.Count != 1 || string.IsNullOrWhiteSpace(keys[0]) || keys[0]!.Length > 200)
        return Results.UnprocessableEntity(new Failure("VALIDATION_FAILED",
            new() { ["Idempotency-Key"] = ["REQUIRED_KEY"] }));
    var session = http.RequestServices.GetRequiredService<WebSession>().Read(http.Request);
    if (session == null)
        return HttpMethods.IsGet(http.Request.Method) ? Results.NotFound(new Failure("NOT_FOUND"))
            : Results.Json(new Failure("SESSION_REQUIRED"), statusCode: 401);
    http.Items["attempt"] = WebSession.Attempt(session, keys[0]!);
    return await next(context);
});

web.MapGet("/submission", async (HttpContext http, IRequestStore store, CancellationToken ct) =>
{
    var result = await store.Find((string)http.Items["attempt"]!, ct);
    return result == null ? Results.NotFound(new Failure("NOT_FOUND")) : Results.Ok(Receipt.From(result));
});

web.MapPost("/requests", async (HttpContext http, Intake intake, CancellationToken ct) =>
{
    if (!http.Request.HasJsonContentType()) return Results.Json(new Failure("JSON_REQUIRED"), statusCode: 415);
    var size = http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
    if (size is { IsReadOnly: false }) size.MaxRequestBodySize = 32768;
    Draft? draft;
    try { draft = await http.Request.ReadFromJsonAsync<Draft>(ct); }
    catch (JsonException) { draft = null; }
    catch (BadHttpRequestException e) { return Results.Json(new Failure("BAD_REQUEST"), statusCode: e.StatusCode); }
    if (draft == null) return Results.UnprocessableEntity(new Failure("VALIDATION_FAILED"));
    var result = await intake.Submit((string)http.Items["attempt"]!, draft, ct);
    return Results.Json(result.Body, statusCode: result.Status);
});

app.Run();

public partial class Program;

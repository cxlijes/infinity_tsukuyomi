using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Infinity.Application;
using Infinity.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Infinity.Tests;

public class IntakeTests : IAsyncLifetime
{
    private readonly string schema = "test_" + Guid.NewGuid().ToString("N");
    private readonly string testDb = Environment.GetEnvironmentVariable("INFINITY_TEST_DB")
        ?? throw new InvalidOperationException("Set INFINITY_TEST_DB to a test PostgreSQL connection string.");
    private NpgsqlConnection admin = null!;
    private WebApplicationFactory<Program> app = null!;
    private StudioDb db = null!;
    private HttpClient client = null!;
    private string connection = null!;
    private static readonly Consent Consent = new("test-v1", true);
    private static readonly Draft Valid = new("estimate", "8 (900) 000-00-00", Consent,
        "ppf", ["front"], "gle", null, "Test", "Private");

    private WebApplicationFactory<Program> Factory(bool open) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseSetting("ConnectionStrings:Studio", connection);
            b.UseSetting("Intake:Open", open.ToString());
            b.UseSetting("Intake:ConsentRevision", "test-v1");
            b.UseSetting("Intake:Schedule:TimeZone", "UTC");
            b.UseSetting("Intake:Schedule:Days:0", "Monday");
            b.UseSetting("Intake:Schedule:Opens", "09:00");
            b.UseSetting("Intake:Schedule:Closes", "18:00");
        });

    public async Task InitializeAsync()
    {
        admin = new NpgsqlConnection(testDb);
        await admin.OpenAsync();
        await new NpgsqlCommand($"CREATE SCHEMA {schema}", admin).ExecuteNonQueryAsync();
        connection = new NpgsqlConnectionStringBuilder(testDb)
        {
            SearchPath = schema, Pooling = false
        }.ConnectionString;
        db = new StudioDb(new DbContextOptionsBuilder<StudioDb>().UseNpgsql(connection).Options);
        await db.Database.MigrateAsync();
        app = Factory(true);
        client = app.CreateClient();
        client.DefaultRequestHeaders.Add("Idempotency-Key", "attempt");
        (await client.GetAsync("/api/v1/catalog")).EnsureSuccessStatusCode();
    }

    public async Task DisposeAsync()
    {
        client?.Dispose();
        if (app != null) await app.DisposeAsync();
        if (db != null) await db.DisposeAsync();
        if (admin.State == System.Data.ConnectionState.Open)
            await new NpgsqlCommand($"DROP SCHEMA IF EXISTS {schema} CASCADE", admin).ExecuteNonQueryAsync();
        await admin.DisposeAsync();
    }

    private const string Post = "/api/v1/web/requests";
    private const string Get = "/api/v1/web/submission";

    [Fact]
    public async Task CatalogIsSeededWithoutCreatingRequests()
    {
        var catalog = await client.GetFromJsonAsync<JsonElement>("/api/v1/catalog");
        var services = catalog.GetProperty("services");
        Assert.Equal(6, services.GetArrayLength());
        Assert.Equal(19, services.EnumerateArray().Sum(s => s.GetProperty("variants").GetArrayLength()));
        Assert.Empty(await db.Requests.ToListAsync());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/openapi/v1.yaml")).StatusCode);
    }

    [Fact]
    public async Task ConcurrentRetryReturnsOneReceiptEvenAfterCatalogChange()
    {
        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => client.PostAsJsonAsync(Post, Valid)));
        var created = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        var receipt = await created.Content.ReadAsStringAsync();
        foreach (var response in responses) Assert.Equal(receipt, await response.Content.ReadAsStringAsync());
        Assert.DoesNotContain("Private", receipt);
        Assert.DoesNotContain("900000", receipt);
        var json = JsonDocument.Parse(receipt).RootElement;
        Assert.Equal(JsonValueKind.Null, json.GetProperty("visit").ValueKind);
        Assert.Equal("Передняя часть", json.GetProperty("summary").GetProperty("variants")[0].GetString());

        await db.Services.Where(s => s.Id == "ppf").ExecuteUpdateAsync(s => s.SetProperty(x => x.Available, false));
        Assert.Equal(receipt, await client.GetStringAsync(Get));
        Assert.Equal(receipt, await (await client.PostAsJsonAsync(Post, Valid)).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync(Post, Valid with { Comment = "Changed" })).StatusCode);

        var request = await db.Requests.SingleAsync();
        Assert.Equal("+79000000000", request.Phone);
        Assert.Equal("test-v1", request.ConsentRevision);
        Assert.Null(request.VehicleText);
        Assert.Equal("new", request.Status);
        Assert.Equal(request.Id, (await db.ContactTasks.SingleAsync()).RequestId);
        Assert.Equal(request.Id, (await db.Events.SingleAsync()).RequestId);
        Assert.Equal(request.Id, (await db.Submissions.SingleAsync()).RequestId);
    }

    [Fact]
    public async Task OtherSessionCannotReadReceipt()
    {
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(Post, Valid)).StatusCode);
        using var other = app.CreateClient();
        other.DefaultRequestHeaders.Add("Idempotency-Key", "attempt");
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.PostAsJsonAsync(Post, Valid)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(Get)).StatusCode);
        await other.GetAsync("/api/v1/catalog");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(Get)).StatusCode);
    }

    [Fact]
    public async Task InvalidDraftsNeverCreateRequests()
    {
        Draft[] invalid = [
            Valid with { Phone = "123" }, Valid with { Consent = new("old", true) },
            Valid with { Consent = new("test-v1", false) }, Valid with { Intent = "unknown" },
            Valid with { ServiceId = "unknown" }, Valid with { VariantIds = ["wheels"] },
            Valid with { VariantIds = ["front", "front"] }, Valid with { VariantIds = ["front", "body"] },
            Valid with { ServiceId = null }, Valid with { ProjectId = "unknown" }
        ];
        foreach (var item in invalid)
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsJsonAsync(Post, item)).StatusCode);
        await db.Services.Where(s => s.Id == "ppf").ExecuteUpdateAsync(s => s.SetProperty(x => x.Available, false));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsJsonAsync(Post, Valid)).StatusCode);
        client.DefaultRequestHeaders.Clear();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsJsonAsync(Post, Valid)).StatusCode);
        Assert.Empty(await db.Requests.ToListAsync());
        Assert.Empty(await db.ContactTasks.ToListAsync());
    }

    [Fact]
    public async Task DifferentKeysAllowIndependentRequestsWithSamePhone()
    {
        var minimal = new { intent = "consultation", phone = "+79000000000", consent = Consent };
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(Post, minimal)).StatusCode);
        client.DefaultRequestHeaders.Clear();
        client.DefaultRequestHeaders.Add("Idempotency-Key", "another");
        var multi = Valid with { ServiceId = "interior", VariantIds = ["wheel", "trim"], ProjectId = null };
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(Post, multi)).StatusCode);
        Assert.Equal(2, await db.Requests.CountAsync());
        Assert.Equal(2, await db.ContactTasks.CountAsync());
    }

    [Fact]
    public async Task FailedContactTaskRollsBackEntireSubmission()
    {
        await db.Database.ExecuteSqlRawAsync("""ALTER TABLE "ContactTasks" ADD CONSTRAINT reject_task CHECK (false)""");
        var result = await client.PostAsJsonAsync(Post, Valid);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, result.StatusCode);
        Assert.Contains("SERVICE_UNAVAILABLE", await result.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Get)).StatusCode);
        Assert.Empty(await db.Requests.ToListAsync());
        Assert.Empty(await db.Events.ToListAsync());
        await db.Database.ExecuteSqlRawAsync("""ALTER TABLE "ContactTasks" DROP CONSTRAINT reject_task""");
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(Post, Valid)).StatusCode);
        Assert.Single(await db.Requests.ToListAsync());
    }

    [Fact]
    public async Task ClosedIntakeRejectsBeforeSaving()
    {
        await using var closed = Factory(false);
        using var other = closed.CreateClient();
        await other.GetAsync("/api/v1/catalog");
        other.DefaultRequestHeaders.Add("Idempotency-Key", "closed");
        var result = await other.PostAsJsonAsync(Post, Valid);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, result.StatusCode);
        Assert.Contains("INTAKE_CLOSED", await result.Content.ReadAsStringAsync());
        Assert.Empty(await db.Requests.ToListAsync());
    }
}

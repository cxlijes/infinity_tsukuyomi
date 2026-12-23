using System.Collections.Concurrent;
using System.Xml.Linq;
using Infinity.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

[assembly: CollectionBehavior(MaxParallelThreads = 3)]

namespace Infinity.Tests;

public abstract class ApiTest : IAsyncLifetime
{
    // Both the startup key-ring check and test cookies must stay inside the test host.
    private sealed class TestKeys : IXmlRepository
    {
        private readonly ConcurrentQueue<XElement> keys = new();
        public IReadOnlyCollection<XElement> GetAllElements() => keys.Select(k => new XElement(k)).ToArray();
        public void StoreElement(XElement element, string friendlyName) => keys.Enqueue(new XElement(element));
    }

    private readonly string schema = "test_" + Guid.NewGuid().ToString("N");
    private readonly string testDb = Environment.GetEnvironmentVariable("INFINITY_TEST_DB")
        ?? throw new InvalidOperationException("Set INFINITY_TEST_DB to a test PostgreSQL connection string.");
    private NpgsqlConnection admin = null!;
    protected WebApplicationFactory<Program> app = null!;
    protected StudioDb db = null!;
    protected HttpClient client = null!;
    private string connection = null!;

    protected virtual void Configure(IWebHostBuilder builder) { }

    protected WebApplicationFactory<Program> Factory(bool open) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.ConfigureServices(services => services.AddDataProtection()
                .AddKeyManagementOptions(options => options.XmlRepository = new TestKeys()));
            b.UseSetting("ConnectionStrings:Studio", connection);
            b.UseSetting("Intake:Open", open.ToString());
            b.UseSetting("Intake:ConsentRevision", "test-v1");
            b.UseSetting("Intake:Schedule:TimeZone", "UTC");
            b.UseSetting("Intake:Schedule:Days:0", "Monday");
            b.UseSetting("Intake:Schedule:Opens", "09:00");
            b.UseSetting("Intake:Schedule:Closes", "18:00");
            Configure(b);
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
}

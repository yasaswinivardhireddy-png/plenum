extern alias Ingest;

using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Azure.Data.Tables;
using Ingest::Plenum.Ingest;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using Plenum.Api;
using Plenum.Api.Services;
using Plenum.Contracts;
using Plenum.Data;

[assembly: AssemblyFixture(typeof(Plenum.IntegrationTests.Platform))]

namespace Plenum.IntegrationTests;

/// <summary>
/// The API with real databases: SQL Server, MongoDB and Azure Storage. Only the devices and the work-order system are
/// replaced. Two customers, north and south, look the same on purpose: both have the controllers 1001 to 1003.
/// </summary>
public sealed class Platform : IAsyncLifetime
{
    public const string Password = "correct horse battery staple";
    private readonly string run = Guid.NewGuid().ToString("N")[..8];
    private readonly string server = Environment.GetEnvironmentVariable("PLENUM_TEST_SQL")
        ?? @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=true";
    private readonly string mongo = Environment.GetEnvironmentVariable("PLENUM_TEST_MONGO") ?? "mongodb://127.0.0.1:27017";
    private readonly string storage = Environment.GetEnvironmentVariable("PLENUM_TEST_STORAGE") ?? "UseDevelopmentStorage=true";
    private WebApplicationFactory<Program> app = null!;

    public string North => $"north-{run}";
    public string South => $"south-{run}";
    public string SqlOwner { get; private set; } = "";
    public string SqlService { get; private set; } = "";
    public FakeDevices Devices { get; } = new();
    public FakeWorkOrders WorkOrders { get; } = new();
    public StateStore States { get; private set; } = null!;
    public TelemetryStore Telemetry { get; private set; } = null!;
    public MessageHandler Ingest { get; private set; } = null!;
    public OfflineMonitor OfflineMonitor { get; private set; } = null!;
    public HttpMessageHandler HttpHandler => app.Server.CreateHandler();

    public static string Gateway(string tenant) => $"gw-{tenant}";

    public async ValueTask InitializeAsync()
    {
        SqlOwner = new SqlConnectionStringBuilder(server) { InitialCatalog = $"PlenumTest_{run}" }.ToString();
        var settings = new Dictionary<string, string?> { ["ConnectionStrings:SqlAdmin"] = SqlOwner };
        SqlService = SqlOwner;
        if (new SqlConnectionStringBuilder(server).UserID.Length > 0)
        {
            // LocalDB knows Windows users only. With a full SQL Server, the tests use the same limited login as production.
            var (name, password) = ($"service_{run}", $"Aa1!{Guid.NewGuid():N}");
            (settings["ServiceLogin:Name"], settings["ServiceLogin:Password"]) = (name, password);
            SqlService = new SqlConnectionStringBuilder(SqlOwner) { UserID = name, Password = password }.ToString();
        }
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        await Setup.MigrateAsync(configuration);
        await Setup.MigrateAsync(configuration);  // Must be repeatable.
        foreach (var tenant in new[] { North, South }) await Setup.OnboardAsync(SqlOwner, Customer(tenant), Password);

        States = new StateStore(new MongoClient(mongo).GetDatabase($"plenum_test_{run}"));
        await States.CreateIndexesAsync(default);
        Telemetry = new TelemetryStore(new TableServiceClient(storage));
        await Telemetry.CreateAsync(default);
        var comfort = Options.Create(new ComfortOptions());
        var alarms = new AlarmStore(SqlService);
        Ingest = new MessageHandler(new GatewayDirectory(SqlService, new NoCacheClock()), Telemetry, States, alarms, comfort, TimeProvider.System, NullLogger<MessageHandler>.Instance);
        OfflineMonitor = new OfflineMonitor(States, alarms, comfort, TimeProvider.System, NullLogger<OfflineMonitor>.Instance);

        app = new WebApplicationFactory<Program>().WithWebHostBuilder(host => host
            .UseEnvironment("Development")
            .UseSetting("ConnectionStrings:Sql", SqlService)
            .UseSetting("Auth:SigningKey", Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray()))
            .UseSetting("Live:CheckAccountsEvery", "00:00:01")
            .UseSetting("RateLimits:SignInsPerMinute", "1000")
            .UseSetting("RateLimits:RequestsPerSecond", "10000")
            .ConfigureTestServices(services => services
                .AddSingleton(States).AddSingleton(Telemetry)
                .AddSingleton<IDeviceCommands>(Devices).AddSingleton<IWorkOrders>(WorkOrders)));
        // Starts the server now. Tests that run in parallel would otherwise start one each.
        app.CreateClient().Dispose();
    }

    public static Setup.Customer Customer(string tenant) => new(tenant, $"Customer {tenant}",
        [new("Tower", "Bengaluru", Gateway(tenant), [new(1001, "Room 1", "1"), new(1002, "Room 2", "1"), new(1003, "Room 3", "2")])],
        [.. Roles.All.Select(role => new Setup.CustomerUser($"{role}@{tenant}.example".ToLowerInvariant(), $"{role} of {tenant}", role))]);

    public WebApplicationFactory<Program> With(Action<IWebHostBuilder> change) => app.WithWebHostBuilder(change);
    public HttpClient Anonymous() => app.CreateClient();
    public HttpClient Browser() => app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    public async Task<(HttpClient Client, Session Session)> SignInAsync(string tenant, string role)
    {
        var client = app.CreateClient();
        var response = await client.PostAsJsonAsync("/api/v1/auth/token", new { email = $"{role}@{tenant}.example".ToLowerInvariant(), password = Password });
        response.EnsureSuccessStatusCode();
        var session = (await response.Content.ReadFromJsonAsync<Session>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);
        return (client, session);
    }

    public async Task<HttpClient> AsAsync(string tenant, string role) => (await SignInAsync(tenant, role)).Client;

    /// <summary>Adds a zone of its own for one test, so that tests do not disturb each other.</summary>
    public async Task<(int ZoneId, uint Controller)> NewZoneAsync(string tenant)
    {
        var controller = (uint)Random.Shared.Next(10_000, 4_000_000);
        using var admin = await AsAsync(tenant, Roles.Admin);
        var response = await admin.PostAsJsonAsync("/api/v1/zones", new { gatewayId = Gateway(tenant), controller, name = $"Zone {controller}", floor = "9" });
        response.EnsureSuccessStatusCode();
        return ((await response.Content.ReadFromJsonAsync<ZoneView>())!.Id, controller);
    }

    public static IncomingMessage Message(string gateway, params Reading[] readings) =>
        new(gateway, MessageBody.TelemetryType, MessageBody.Pack(new Telemetry(readings), MessageJson.Default.Telemetry));

    /// <summary>Raises a real "too warm" alarm by sending the readings that cause it.</summary>
    public async Task<AlarmView> RaiseAlarmAsync(string tenant, int zoneId, uint controller)
    {
        // The last reading is from now. An older one would count as offline when another test checks for silent zones.
        var start = DateTimeOffset.UtcNow.AddMinutes(-11);
        await Ingest.HandleAsync([Message(Gateway(tenant), [.. Enumerable.Range(0, 12).Select(minute => Reading(controller, start.AddMinutes(minute), 27))])], default);
        using var client = await AsAsync(tenant, Roles.Viewer);
        return Assert.Single((await client.GetFromJsonAsync<AlarmPage>($"/api/v1/alarms?zoneId={zoneId}"))!.Items);
    }

    public static Reading Reading(uint controller, DateTimeOffset at, double temperature) =>
        new(controller, DateTimeOffset.FromUnixTimeMilliseconds(at.ToUnixTimeMilliseconds()), temperature, 13.5, 13, 210, 70, 0, 24, 21, true);

    public async ValueTask DisposeAsync()
    {
        await app.DisposeAsync();
        await new MongoClient(mongo).DropDatabaseAsync($"plenum_test_{run}");
        SqlConnection.ClearAllPools();
        await using var connection = new SqlConnection(server);
        await connection.OpenAsync();
        await using var drop = connection.CreateCommand();
        drop.CommandText = $"ALTER DATABASE [PlenumTest_{run}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [PlenumTest_{run}];";
        await drop.ExecuteNonQueryAsync();
    }

    /// <summary>Makes every cached gateway look old, so that a new zone counts at once.</summary>
    private sealed class NoCacheClock : TimeProvider
    {
        private long calls;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddMinutes(Interlocked.Increment(ref calls));
    }
}

public sealed class FakeDevices : IDeviceCommands
{
    public ConcurrentQueue<(string Gateway, SetpointCommand Command)> Received { get; } = new();
    public ConcurrentDictionary<uint, ProblemException> Failures { get; } = new();

    public async Task<SetpointResult> ChangeSetpointAsync(string gatewayId, SetpointCommand command, CancellationToken stop)
    {
        await Task.Delay(20, stop);
        if (Failures.TryGetValue(command.Controller, out var failure)) throw failure;
        Received.Enqueue((gatewayId, command));
        return new SetpointResult(command.CoolSetpoint, command.HeatSetpoint);
    }

    public int Count(uint controller) => Received.Count(entry => entry.Command.Controller == controller);
}

public sealed class FakeWorkOrders : IWorkOrders
{
    private readonly ConcurrentDictionary<string, int> numbers = new();

    public bool Available { get; set; } = true;
    public ConcurrentDictionary<string, NewWorkOrder> Orders { get; } = new();

    public Task<int> CreateAsync(NewWorkOrder order, CancellationToken stop)
    {
        if (!Available) return new NoWorkOrders().CreateAsync(order, stop);
        Orders[order.ExternalId] = order;
        return Task.FromResult(numbers.GetOrAdd(order.ExternalId, _ => numbers.Count + 1));
    }

    public Task<IReadOnlyList<WorkOrderView>> HistoryAsync(string site, string location, int max, CancellationToken stop) =>
        Task.FromResult<IReadOnlyList<WorkOrderView>>([]);
}

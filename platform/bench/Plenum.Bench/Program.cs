// Load test of the ingest service. Sends the readings of a large customer, kills the service again and again while it
// works on them, and then counts what has arrived. Use run.sh, which starts everything this needs.
//
//   Plenum.Bench [--gateways 10] [--zones 100] [--rounds 300] [--crashes 5]

using System.Diagnostics;
using System.Text.Json;
using Azure.Data.Tables;
using Azure.Messaging.EventHubs;
using Azure.Messaging.EventHubs.Producer;
using MongoDB.Driver;
using Plenum.Api;
using Plenum.Contracts;
using Plenum.Data;

int Option(string name, int fallback) => Array.IndexOf(args, name) is >= 0 and var at ? int.Parse(args[at + 1], null) : fallback;
string Setting(string name) => Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException($"Set {name}.");
var (gateways, zones, rounds, crashes) = (Option("--gateways", 10), Option("--zones", 100), Option("--rounds", 300), Option("--crashes", 5));

var tenant = $"load-{Guid.NewGuid():N}"[..12];
var owner = Setting("BENCH_SQL");
await Setup.OnboardAsync(owner, new Setup.Customer(tenant, "Load test", [.. Enumerable.Range(1, gateways).Select(gateway => new Setup.CustomerSite(
    $"Site {gateway}", "Pune", $"{tenant}-gw{gateway}", [.. Enumerable.Range(1, zones).Select(zone => new Setup.CustomerZone(zone, $"Zone {zone}", "1"))]))], []), "unused password");
var assigned = new Dictionary<(string Gateway, long Controller), (int Site, int Zone)>();
await using (var connection = await Sql.OpenAsync(owner, tenant, default))
await using (var list = Sql.Command(connection, "SELECT GatewayId, Controller, SiteId, ZoneId FROM dbo.Zones;"))
await using (var rows = await list.ExecuteReaderAsync())
    while (await rows.ReadAsync()) assigned[(rows.GetString(0), rows.GetInt64(1))] = (rows.GetInt32(2), rows.GetInt32(3));

var states = new StateStore(new MongoClient(Setting("BENCH_MONGO")).GetDatabase("plenum"));
var telemetry = new TelemetryStore(new TableServiceClient(Setting("BENCH_STORAGE")));
// The emulator takes a while to start, and it accepts about 1 MB in 10 seconds.
await using var producer = new EventHubProducerClient(Setting("BENCH_EVENTHUB"), "telemetry",
    new EventHubProducerClientOptions { RetryOptions = { MaximumRetries = 30, MaximumDelay = TimeSpan.FromSeconds(10) } });

// Every round is a reading of every zone, two seconds apart, ending now.
var last = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
var first = last.AddSeconds(-2 * (rounds - 1));
var readings = gateways * zones * rounds;
long messageBytes = 0;
var killer = CrashAsync();
await Parallel.ForEachAsync(Enumerable.Range(1, gateways), async (gateway, stop) =>
{
    var (name, random) = ($"{tenant}-gw{gateway}", new Random(gateway));
    foreach (var chunk in Enumerable.Range(0, rounds).Chunk(20))
    {
        var events = chunk.Select(round =>
        {
            var at = first.AddSeconds(2 * round);
            var body = MessageBody.Pack(new Telemetry([.. Enumerable.Range(1, zones).Select(zone => new Reading((uint)zone, at,
                Math.Round(23 + random.NextDouble(), 2), 13.2, 13.1, Math.Round(200 + 20 * random.NextDouble(), 2), Math.Round(60 + 5 * random.NextDouble(), 2), 0, 24, 21, true))]), MessageJson.Default.Telemetry);
            Interlocked.Add(ref messageBytes, body.Length);
            return new EventData(body) { Properties = { [MessageBody.TypeProperty] = MessageBody.TelemetryType, ["iothub-connection-device-id"] = name } };
        });
        await producer.SendAsync(events, new SendEventOptions { PartitionKey = name }, stop);
    }
});

for (var deadline = DateTime.UtcNow.AddMinutes(15); await ProgressAsync() < readings; await Task.Delay(500))
    if (DateTime.UtcNow > deadline) throw new TimeoutException("The service has not caught up.");
var crashedAfter = await killer;

var (missing, repeated) = (0, 0);
await Parallel.ForEachAsync(assigned.Values, new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (row, stop) =>
{
    var times = (await telemetry.ReadAsync(tenant, row.Site, row.Zone, first, last, stop)).Select(reading => reading.At).ToList();
    var distinct = times.ToHashSet();
    Interlocked.Add(ref missing, Enumerable.Range(0, rounds).Count(round => !distinct.Contains(first.AddSeconds(2 * round))));
    Interlocked.Add(ref repeated, times.Count - distinct.Count);
});
Console.WriteLine(JsonSerializer.Serialize(new
{
    readings, messages = gateways * rounds, bytesPerReading = Math.Round((double)messageBytes / readings, 1), crashedAfter, missing, repeated,
}));
return missing + repeated == 0 ? 0 : 1;

// How many readings the service has worked through. It takes those of a zone one after the other.
async Task<int> ProgressAsync() =>
    (await states.ZonesAsync(tenant, assigned.Values.Select(row => row.Zone), default)).Sum(zone => (int)(zone.At - first).TotalSeconds / 2 + 1);

// Kills the service again and again, evenly spread over its work. It gets no chance to finish anything. Docker starts it again.
async Task<List<int>> CrashAsync()
{
    var crashedAfter = new List<int>();
    while (crashedAfter.Count < crashes)
    {
        await Task.Delay(250);
        var progress = await ProgressAsync();
        if (progress <= readings / (crashes + 1) * (crashedAfter.Count + 1)) continue;
        using var kill = Process.Start("sudo", "pkill -9 -f [P]lenum.Ingest.dll");  // The brackets keep pkill from finding itself.
        await kill.WaitForExitAsync();
        if (kill.ExitCode == 0) crashedAfter.Add(progress);
    }
    return crashedAfter;
}

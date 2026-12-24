// Load test of the ingest service. Sends the readings of a large customer as fast as the event stream takes them, may
// kill the service again and again meanwhile, and then counts what has arrived.
//
//   Plenum.Bench [--gateways 10] [--zones 100] [--rounds 300] [--crashes 0]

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
var (gateways, zones, rounds, crashes) = (Option("--gateways", 10), Option("--zones", 100), Option("--rounds", 300), Option("--crashes", 0));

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
await using var producer = new EventHubProducerClient(Setting("BENCH_EVENTHUB"), "telemetry");

// Every round is a reading of every zone, two seconds apart, ending now.
var last = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
var first = last.AddSeconds(-2 * (rounds - 1));
long messageBytes = 0;
var started = Stopwatch.GetTimestamp();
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
var sent = Stopwatch.GetElapsedTime(started);

for (var deadline = DateTime.UtcNow.AddMinutes(20); ; await Task.Delay(500))
{
    var current = await states.ZonesAsync(tenant, assigned.Values.Select(row => row.Zone), default);
    if (current.Count == assigned.Count && current.All(zone => zone.At == last)) break;
    if (DateTime.UtcNow > deadline) throw new TimeoutException($"Only {current.Count(zone => zone.At == last)} of {assigned.Count} zones are up to date.");
}
var stored = Stopwatch.GetElapsedTime(started);
var kills = await killer;

var (missing, repeated) = (0, 0);
await Parallel.ForEachAsync(assigned.Values, new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (row, stop) =>
{
    var times = (await telemetry.ReadAsync(tenant, row.Site, row.Zone, first, last, stop)).Select(reading => reading.At).ToList();
    var distinct = times.ToHashSet();
    Interlocked.Add(ref missing, Enumerable.Range(0, rounds).Count(round => !distinct.Contains(first.AddSeconds(2 * round))));
    Interlocked.Add(ref repeated, times.Count - distinct.Count);
});
var readings = gateways * zones * rounds;
Console.WriteLine(JsonSerializer.Serialize(new
{
    readings, messages = gateways * rounds, bytesPerReading = Math.Round((double)messageBytes / readings, 1), crashes = kills,
    sendSeconds = Math.Round(sent.TotalSeconds, 1), storeSeconds = Math.Round(stored.TotalSeconds, 1),
    readingsPerSecond = Math.Round(readings / stored.TotalSeconds), missing, repeated,
}));
return missing + repeated == 0 && kills == crashes ? 0 : 1;

// Kills the process without a chance to finish anything. Docker starts it again.
async Task<int> CrashAsync()
{
    var done = 0;
    for (; done < crashes; done++)
    {
        await Task.Delay(TimeSpan.FromSeconds(4));
        var pid = await RunAsync("docker", "inspect -f {{.State.Pid}} plenum-ingest-1");
        if (pid.Trim() == "0") { done--; continue; }
        await RunAsync("sudo", $"kill -9 {pid.Trim()}");
    }
    return done;
}

static async Task<string> RunAsync(string program, string arguments)
{
    using var process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true })!;
    var text = await process.StandardOutput.ReadToEndAsync();
    await process.WaitForExitAsync();
    return text;
}

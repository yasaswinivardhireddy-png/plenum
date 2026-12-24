using System.Diagnostics;
using System.Globalization;
using System.IO.BACnet;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Plenum.Api;

namespace Plenum.EndToEnd;

/// <summary>
/// The whole platform in containers, from the controller firmware to the API. Needs "docker compose up" on a Linux host,
/// because the tests also act as a technician who is connected to the building network.
/// </summary>
[Collection("stack")]
public sealed class StackTests(ITestOutputHelper output)
{
    private const double PollSeconds = 2;
    private static readonly Uri Address = new(Environment.GetEnvironmentVariable("PLENUM_URL") ?? "http://localhost:5080");
    private static readonly string Password = Environment.GetEnvironmentVariable("DEMO_PASSWORD") ?? "";
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_room_of_both_customers_reports()
    {
        foreach (var (tenant, rooms) in new[] { ("meridian", 5), ("lakeside", 2) })
        {
            using var client = await SignInAsync($"operator@{tenant}.example");
            var zones = await UntilAsync(TimeSpan.FromSeconds(90), () => ZonesAsync(client), zones => zones.Count == rooms && zones.All(zone => zone.Online));
            Assert.All(zones, zone => Assert.InRange(zone.Latest!.ZoneTemp, 15, 35));
        }
    }

    [Fact]
    public async Task A_new_controller_appears_and_can_be_assigned()
    {
        using var admin = await SignInAsync("admin@meridian.example");
        var controllers = await UntilAsync(TimeSpan.FromSeconds(90),
            async () => (await admin.GetFromJsonAsync<List<ControllerView>>("/api/v1/controllers", Stop))!, list => list.Count >= 6);
        var spare = controllers.Single(controller => controller.Instance == 1006);
        if (spare.ZoneId is { } assigned) (await admin.DeleteAsync($"/api/v1/zones/{assigned}", Stop)).EnsureSuccessStatusCode();

        var response = await admin.PostAsJsonAsync("/api/v1/zones", new { gatewayId = spare.GatewayId, controller = 1006, name = "Server room", floor = "Floor 2" }, Stop);
        response.EnsureSuccessStatusCode();
        var zone = (await response.Content.ReadFromJsonAsync<ZoneView>(Stop))!;
        await UntilAsync(TimeSpan.FromSeconds(40), async () => (await admin.GetFromJsonAsync<ZoneView>($"/api/v1/zones/{zone.Id}", Stop))!, view => view.Online);
        (await admin.DeleteAsync($"/api/v1/zones/{zone.Id}", Stop)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task A_setpoint_travels_from_the_browser_to_the_controller_and_back()
    {
        using var client = await SignInAsync("operator@meridian.example");
        var zone = await ZoneAsync(client, 1005);
        var times = new List<double>();
        for (var i = 0; i < 40; i++)
        {
            var (cool, heat) = (24 + i % 5 * 0.5, 20 + i % 3 * 0.5);
            using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/zones/{zone.Id}/setpoint") { Content = JsonContent.Create(new { coolSetpoint = cool, heatSetpoint = heat, reason = "End-to-end test" }) };
            request.Headers.Add("Idempotency-Key", $"{Guid.NewGuid()}");
            var started = Stopwatch.GetTimestamp();
            var response = await client.SendAsync(request, Stop);
            times.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Stop));
            if (i % 10 != 9) continue;

            // Ask the controller itself, past the whole platform.
            using var technician = new Technician("172.30.1.1");
            Assert.Equal((cool, heat), (technician.Read(1005, BacnetObjectTypes.OBJECT_ANALOG_VALUE, 1), technician.Read(1005, BacnetObjectTypes.OBJECT_ANALOG_VALUE, 2)));
            await UntilAsync(TimeSpan.FromSeconds(10), () => ZoneAsync(client, 1005), view => view.Latest?.CoolSetpoint == cool);
        }
        times.Sort();
        Report("setpoint_round_trip_ms", new { count = times.Count, p50 = Math.Round(times[times.Count / 2]), p95 = Math.Round(times[(int)(times.Count * 0.95)]), max = Math.Round(times[^1]) });
        Assert.True(times[times.Count / 2] < 1000);
    }

    [Fact]
    public async Task Every_kind_of_fault_raises_an_alarm_and_the_repair_clears_it()
    {
        using var client = await SignInAsync("operator@meridian.example");
        (uint Controller, int Fault, string Name)[] faults = [(1001, 2, "damper stuck"), (1002, 3, "reheat valve leaks"), (1003, 4, "sensor stuck"), (1004, 6, "more heat than planned")];
        await UntilAsync(TimeSpan.FromSeconds(90), () => ZonesAsync(client), zones => zones.Count(zone => zone is { Online: true, OpenAlarms: 0 }) >= 4);
        using (var technician = new Technician("172.30.1.1"))
            foreach (var (controller, fault, _) in faults) technician.SetFault(controller, fault);

        var started = Stopwatch.GetTimestamp();
        var detected = new Dictionary<uint, double>();
        await UntilAsync(TimeSpan.FromMinutes(4), () => ZonesAsync(client), zones =>
        {
            foreach (var zone in zones.Where(zone => zone.OpenAlarms > 0)) detected.TryAdd((uint)zone.Controller, Stopwatch.GetElapsedTime(started).TotalSeconds);
            return faults.All(fault => detected.ContainsKey(fault.Controller));
        });
        var alarms = (await client.GetFromJsonAsync<AlarmPage>("/api/v1/alarms", Stop))!.Items;
        Assert.All(faults, fault => Assert.Contains(alarms, alarm => alarm.Kind == "too-warm" && detected.ContainsKey(fault.Controller)));
        Report("fault_detection_seconds", faults.ToDictionary(fault => fault.Name, fault => Math.Round(detected[fault.Controller])));

        using (var technician = new Technician("172.30.1.1"))
            foreach (var (controller, _, _) in faults) technician.SetFault(controller, 1);
        await UntilAsync(TimeSpan.FromMinutes(4), () => ZonesAsync(client), zones => zones.All(zone => zone.OpenAlarms == 0));
    }

    [Fact]
    public async Task An_internet_outage_and_a_crash_leave_no_gap_in_the_history()
    {
        using var client = await SignInAsync("operator@lakeside.example");
        var zone = await UntilAsync(TimeSpan.FromSeconds(90), () => ZoneAsync(client, 2001), zone => zone.Online);
        var from = DateTimeOffset.UtcNow;

        await RunAsync("docker", "network disconnect plenum_uplink plenum-lakeside-gateway-1");
        await Task.Delay(TimeSpan.FromSeconds(30), Stop);
        Assert.False((await ZoneAsync(client, 2001)).Online);
        Assert.Equal(HttpStatusCode.GatewayTimeout, await ChangeSetpointAsync(client, zone.Id));
        await RunAsync("docker", "network connect plenum_uplink plenum-lakeside-gateway-1");

        await UntilAsync(TimeSpan.FromMinutes(3), () => ZoneAsync(client, 2001), zone => zone.Online);
        for (var i = 0; i < 3; i++)
        {
            await CrashAsync("plenum-ingest-1");
            await Task.Delay(TimeSpan.FromSeconds(12), Stop);
        }
        await UntilAsync(TimeSpan.FromMinutes(2), () => ZoneAsync(client, 2001), zone => zone.Online);

        var to = DateTimeOffset.UtcNow.AddSeconds(-10);
        var history = await UntilAsync(TimeSpan.FromMinutes(1), () => HistoryAsync(client, zone.Id, from, to), points => points.Count > 0 && to - points[^1].At < TimeSpan.FromSeconds(PollSeconds * 2.5));
        var longestGap = history.Zip(history.Skip(1), (a, b) => (b.At - a.At).TotalSeconds).Max();
        Report("outage_and_crashes", new { readings = history.Count, seconds = Math.Round((to - from).TotalSeconds), longestGapSeconds = Math.Round(longestGap, 1) });
        Assert.True(longestGap < PollSeconds * 2.5, $"There is a gap of {longestGap:0.0} s.");
        Assert.Equal(history.Count, history.Select(point => point.At).Distinct().Count());
        Assert.Equal(HttpStatusCode.OK, await ChangeSetpointAsync(client, zone.Id));
    }

    // ---- Helpers

    private static async Task<HttpClient> SignInAsync(string email)
    {
        var client = new HttpClient { BaseAddress = Address };
        await UntilAsync(TimeSpan.FromMinutes(3), async () =>
        {
            try
            {
                return (await client.GetAsync("/readyz", Stop)).StatusCode;
            }
            catch (HttpRequestException)
            {
                return HttpStatusCode.ServiceUnavailable;
            }
        }, status => status == HttpStatusCode.OK);
        var response = await client.PostAsJsonAsync("/api/v1/auth/token", new { email, password = Password }, Stop);
        response.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await response.Content.ReadFromJsonAsync<Session>(Stop))!.Token);
        return client;
    }

    private static async Task<List<ZoneView>> ZonesAsync(HttpClient client) => (await client.GetFromJsonAsync<List<ZoneView>>("/api/v1/zones", Stop))!;

    private static async Task<ZoneView> ZoneAsync(HttpClient client, long controller) => (await ZonesAsync(client)).Single(zone => zone.Controller == controller);

    private static async Task<List<Point>> HistoryAsync(HttpClient client, int zoneId, DateTimeOffset from, DateTimeOffset to) =>
        (await client.GetFromJsonAsync<List<Point>>($"/api/v1/zones/{zoneId}/telemetry?points=2000&from={from:yyyy-MM-ddTHH:mm:ss.fffZ}&to={to:yyyy-MM-ddTHH:mm:ss.fffZ}", Stop))!;

    private static async Task<HttpStatusCode> ChangeSetpointAsync(HttpClient client, int zoneId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/zones/{zoneId}/setpoint") { Content = JsonContent.Create(new { coolSetpoint = 24, heatSetpoint = 21, reason = "End-to-end test" }) };
        request.Headers.Add("Idempotency-Key", $"{Guid.NewGuid()}");
        return (await client.SendAsync(request, Stop)).StatusCode;
    }

    private static async Task<T> UntilAsync<T>(TimeSpan timeout, Func<Task<T>> read, Func<T, bool> condition)
    {
        for (var end = DateTime.UtcNow + timeout; ; await Task.Delay(500, Stop))
        {
            var value = await read();
            if (condition(value)) return value;
            Assert.True(DateTime.UtcNow < end, $"Timed out after {timeout}. Last value: {JsonSerializer.Serialize(value)}");
        }
    }

    // Ends the process the hard way: no shutdown code runs. Docker then starts the container again.
    private static async Task CrashAsync(string container)
    {
        var pid = (await RunAsync("docker", $"inspect -f {{{{.State.Pid}}}} {container}")).Trim();
        await RunAsync("sudo", $"kill -9 {pid}");
    }

    private static async Task<string> RunAsync(string program, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var text = await process.StandardOutput.ReadToEndAsync(Stop);
        await process.WaitForExitAsync(Stop);
        Assert.True(process.ExitCode == 0, $"{program} {arguments}: {await process.StandardError.ReadToEndAsync(Stop)}");
        return text;
    }

    private void Report(string name, object value)
    {
        var line = JsonSerializer.Serialize(new Dictionary<string, object> { [name] = value });
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("PLENUM_RESULTS") is { Length: > 0 } file) File.AppendAllText(file, line + "\n");
    }
}

/// <summary>Somebody with a laptop on the building network, who talks to the controllers directly.</summary>
internal sealed class Technician : IDisposable
{
    private readonly BacnetClient client;
    private readonly string network;

    public Technician(string localAddress)
    {
        network = localAddress[..(localAddress.LastIndexOf('.') + 1)];
        client = new BacnetClient(new BacnetIpUdpProtocolTransport(47808, localEndpointIp: localAddress), timeout: 1000, retries: 3);
        client.Start();
    }

    public double Read(uint controller, BacnetObjectTypes type, uint instance)
    {
        Assert.True(client.ReadPropertyRequest(AddressOf(controller), new BacnetObjectId(type, instance), BacnetPropertyIds.PROP_PRESENT_VALUE, out var values));
        return Math.Round(Convert.ToDouble(values[0].Value, CultureInfo.InvariantCulture), 2);
    }

    public void SetFault(uint controller, int fault) => Assert.True(client.WritePropertyRequest(AddressOf(controller), new BacnetObjectId(BacnetObjectTypes.OBJECT_MULTI_STATE_VALUE, 1),
        BacnetPropertyIds.PROP_PRESENT_VALUE, [new BacnetValue(BacnetApplicationTags.BACNET_APPLICATION_TAG_UNSIGNED_INT, (uint)fault)], priority: 16));

    public void Dispose() => client.Dispose();

    private BacnetAddress AddressOf(uint controller) => new(BacnetAddressTypes.IP, $"{network}{10 + controller % 10}:47808");
}

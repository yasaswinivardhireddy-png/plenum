using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Plenum.Api;
using Plenum.Api.Security;
using Plenum.Contracts;
using Plenum.Data;

namespace Plenum.IntegrationTests;

public sealed class ApiTests(Platform platform)
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    // ---- Sign-in, roles and tenants

    [Fact]
    public async Task Signs_in_with_the_right_password_only()
    {
        using var client = platform.Anonymous();
        async Task<HttpStatusCode> Try(string email, string password) =>
            (await client.PostAsJsonAsync("/api/v1/auth/token", new { email, password }, Stop)).StatusCode;

        Assert.Equal(HttpStatusCode.OK, await Try($"viewer@{platform.North}.example", Platform.Password));
        Assert.Equal(HttpStatusCode.Unauthorized, await Try($"viewer@{platform.North}.example", "wrong"));
        Assert.Equal(HttpStatusCode.Unauthorized, await Try("nobody@nowhere.example", Platform.Password));
        Assert.Equal(HttpStatusCode.BadRequest, await Try("no address", ""));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/zones", Stop)).StatusCode);
    }

    [Fact]
    public async Task Refuses_a_changed_token()
    {
        var (client, session) = await platform.SignInAsync(platform.North, Roles.Viewer);
        var parts = session.Token.Split('.');
        var claims = JsonSerializer.Deserialize<Dictionary<string, object>>(Convert.FromBase64String(parts[1].Replace('-', '+').Replace('_', '/').PadRight((parts[1].Length + 3) / 4 * 4, '=')))!;
        claims["tenant"] = platform.South;
        parts[1] = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(claims)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", string.Join('.', parts));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/zones", Stop)).StatusCode);
    }

    [Fact]
    public async Task Limits_the_number_of_sign_in_attempts()
    {
        await using var strict = platform.With(host => host.UseSetting("RateLimits:SignInsPerMinute", "3"));
        using var client = strict.CreateClient();
        var answers = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++)
            answers.Add((await client.PostAsJsonAsync("/api/v1/auth/token", new { email = "a@b.example", password = $"{i}" }, Stop)).StatusCode);
        Assert.Equal([401, 401, 401, 429, 429], answers.Select(answer => (int)answer));
    }

    [Fact]
    public async Task Allows_each_role_its_own_actions_only()
    {
        var (zoneId, controller) = await platform.NewZoneAsync(platform.North);
        var alarm = await platform.RaiseAlarmAsync(platform.North, zoneId, controller);
        (HttpMethod Method, string Path, object? Body, string[] Allowed)[] actions =
        [
            (HttpMethod.Get, "/api/v1/zones", null, Roles.All),
            (HttpMethod.Get, "/api/v1/alarms", null, Roles.All),
            (HttpMethod.Put, $"/api/v1/zones/{zoneId}/setpoint", new { coolSetpoint = 24, heatSetpoint = 21, reason = "role test" }, [Roles.Operator, Roles.Admin]),
            (HttpMethod.Post, $"/api/v1/alarms/{alarm.Id}/acknowledge", null, [Roles.Operator, Roles.Admin]),
            (HttpMethod.Put, $"/api/v1/alarms/{alarm.Id}/diagnosis", Diagnosis(null), [Roles.Agent]),
            (HttpMethod.Get, "/api/v1/controllers", null, [Roles.Admin]),
            (HttpMethod.Get, "/api/v1/gateways", null, [Roles.Admin]),
            (HttpMethod.Patch, $"/api/v1/zones/{zoneId}", new { floor = "8" }, [Roles.Admin]),
        ];
        foreach (var role in Roles.All)
        {
            using var client = await platform.AsAsync(platform.North, role);
            foreach (var (method, path, body, allowed) in actions)
            {
                var expected = allowed.Contains(role) ? HttpStatusCode.OK : HttpStatusCode.Forbidden;
                Assert.True(expected == (await SendAsync(client, method, path, body)).StatusCode, $"{role}: {method} {path}");
            }
        }
    }

    [Fact]
    public async Task Hides_everything_that_belongs_to_another_tenant()
    {
        var (zoneId, controller) = await platform.NewZoneAsync(platform.North);
        var alarm = await platform.RaiseAlarmAsync(platform.North, zoneId, controller);
        using var northAgent = await platform.AsAsync(platform.North, Roles.Agent);
        var proposal = (await ReadAsync<AlarmView>(await SendAsync(northAgent, HttpMethod.Put, $"/api/v1/alarms/{alarm.Id}/diagnosis",
            Diagnosis(new { action = "setpoint", coolSetpoint = 23, heatSetpoint = 20, reason = "test" })))).Proposal!;

        using var admin = await platform.AsAsync(platform.South, Roles.Admin);
        using var agent = await platform.AsAsync(platform.South, Roles.Agent);
        (HttpClient Client, HttpMethod Method, string Path, object? Body)[] attempts =
        [
            (admin, HttpMethod.Get, $"/api/v1/zones/{zoneId}", null),
            (admin, HttpMethod.Get, $"/api/v1/zones/{zoneId}/telemetry", null),
            (admin, HttpMethod.Get, $"/api/v1/zones/{zoneId}/work-orders", null),
            (admin, HttpMethod.Put, $"/api/v1/zones/{zoneId}/setpoint", new { coolSetpoint = 30, heatSetpoint = 16, reason = "attack" }),
            (admin, HttpMethod.Patch, $"/api/v1/zones/{zoneId}", new { name = "taken over" }),
            (admin, HttpMethod.Delete, $"/api/v1/zones/{zoneId}", null),
            (admin, HttpMethod.Get, $"/api/v1/alarms/{alarm.Id}", null),
            (admin, HttpMethod.Post, $"/api/v1/alarms/{alarm.Id}/acknowledge", null),
            (admin, HttpMethod.Post, $"/api/v1/alarms/{alarm.Id}/work-order", null),
            (agent, HttpMethod.Put, $"/api/v1/alarms/{alarm.Id}/diagnosis", Diagnosis(null)),
            (admin, HttpMethod.Post, $"/api/v1/proposals/{proposal.Id}/approve", null),
            (admin, HttpMethod.Post, $"/api/v1/proposals/{proposal.Id}/reject", null),
        ];
        foreach (var (client, method, path, body) in attempts)
            Assert.True(HttpStatusCode.NotFound == (await SendAsync(client, method, path, body)).StatusCode, $"{method} {path}");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await SendAsync(admin, HttpMethod.Post, "/api/v1/zones",
            new { gatewayId = Platform.Gateway(platform.North), controller = 5, name = "x", floor = "1" })).StatusCode);

        Assert.DoesNotContain((await admin.GetFromJsonAsync<List<ZoneView>>("/api/v1/zones", Stop))!, zone => zone.Id == zoneId);
        Assert.DoesNotContain((await admin.GetFromJsonAsync<AlarmPage>("/api/v1/alarms?state=all&limit=200", Stop))!.Items, item => item.ZoneId == zoneId);
        Assert.Empty((await admin.GetFromJsonAsync<List<SetpointHistoryView>>($"/api/v1/zones/{zoneId}/setpoints", Stop))!);
        Assert.Equal(0, platform.Devices.Count(controller));
        using var owner = await platform.AsAsync(platform.North, Roles.Viewer);
        var unchanged = await owner.GetFromJsonAsync<AlarmView>($"/api/v1/alarms/{alarm.Id}", Stop);
        Assert.Equal((null, null, "pending"), (unchanged!.AcknowledgedBy, unchanged.WorkOrder, unchanged.Proposal!.Status));
    }

    // ---- Setpoints

    [Fact]
    public async Task Changes_a_setpoint_once_however_often_the_request_is_repeated()
    {
        var (zoneId, controller) = await platform.NewZoneAsync(platform.North);
        using var client = await platform.AsAsync(platform.North, Roles.Operator);
        var key = Guid.NewGuid();
        var change = new { coolSetpoint = 23.5, heatSetpoint = 20, reason = "Too warm in the afternoon" };

        var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => SendAsync(client, HttpMethod.Put, $"/api/v1/zones/{zoneId}/setpoint", change, key)));
        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.OK, answer.StatusCode));
        var sent = platform.Devices.Count(controller);
        var again = await ReadAsync<SetpointView>(await SendAsync(client, HttpMethod.Put, $"/api/v1/zones/{zoneId}/setpoint", change, key));
        Assert.Equal((key, "confirmed", 23.5), (again.ChangeId, again.Status, again.CoolSetpoint));
        Assert.Equal(sent, platform.Devices.Count(controller));
        Assert.Single((await client.GetFromJsonAsync<List<SetpointHistoryView>>($"/api/v1/zones/{zoneId}/setpoints", Stop))!);

        var other = await SendAsync(client, HttpMethod.Put, $"/api/v1/zones/{zoneId}/setpoint", change with { coolSetpoint = 25 }, key);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, other.StatusCode);
    }

    [Fact]
    public async Task Explains_why_a_setpoint_did_not_change_and_can_try_again()
    {
        var (zoneId, controller) = await platform.NewZoneAsync(platform.North);
        using var client = await platform.AsAsync(platform.North, Roles.Operator);
        var key = Guid.NewGuid();
        var change = new { coolSetpoint = 25, heatSetpoint = 21, reason = "Meeting" };
        platform.Devices.Failures[controller] = new ProblemException(504, "The gateway of this building is offline. Nothing was changed.");

        var failed = await SendAsync(client, HttpMethod.Put, $"/api/v1/zones/{zoneId}/setpoint", change, key);
        Assert.Equal((HttpStatusCode.GatewayTimeout, "application/problem+json"), (failed.StatusCode, failed.Content.Headers.ContentType!.MediaType));
        Assert.Contains("offline", await failed.Content.ReadAsStringAsync(Stop), StringComparison.Ordinal);

        platform.Devices.Failures.Clear();
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, HttpMethod.Put, $"/api/v1/zones/{zoneId}/setpoint", change, key)).StatusCode);
        Assert.Equal(1, platform.Devices.Count(controller));
        Assert.Equal("confirmed", Assert.Single((await client.GetFromJsonAsync<List<SetpointHistoryView>>($"/api/v1/zones/{zoneId}/setpoints", Stop))!).Status);
    }

    [Theory]
    [InlineData(31, 21, "between 16 and 30")]
    [InlineData(24, 15, "between 16 and 30")]
    [InlineData(22, 21.5, "at least 1 °C above")]
    public async Task Refuses_unsafe_setpoints_before_they_reach_the_building(double cool, double heat, string because)
    {
        var (zoneId, controller) = await platform.NewZoneAsync(platform.North);
        using var client = await platform.AsAsync(platform.North, Roles.Operator);
        var answer = await SendAsync(client, HttpMethod.Put, $"/api/v1/zones/{zoneId}/setpoint", new { coolSetpoint = cool, heatSetpoint = heat, reason = "test" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, answer.StatusCode);
        Assert.Contains(because, (await answer.Content.ReadFromJsonAsync<JsonElement>(Stop)).GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(0, platform.Devices.Count(controller));
    }

    // ---- Alarms and proposals

    [Fact]
    public async Task Carries_out_an_approved_proposal_once_even_when_two_people_approve()
    {
        var (zoneId, controller) = await platform.NewZoneAsync(platform.North);
        var alarm = await platform.RaiseAlarmAsync(platform.North, zoneId, controller);
        using var agent = await platform.AsAsync(platform.North, Roles.Agent);
        var diagnosed = await ReadAsync<AlarmView>(await SendAsync(agent, HttpMethod.Put, $"/api/v1/alarms/{alarm.Id}/diagnosis",
            Diagnosis(new { action = "setpoint", coolSetpoint = 25.5, heatSetpoint = 21, reason = "The cooling setpoint is lower than the system can reach." })));
        Assert.Equal(("setpoint_too_low", "pending"), (diagnosed.Diagnosis!.Cause, diagnosed.Proposal!.Status));

        using var first = await platform.AsAsync(platform.North, Roles.Operator);
        using var second = await platform.AsAsync(platform.North, Roles.Admin);
        var approve = $"/api/v1/proposals/{diagnosed.Proposal.Id}/approve";
        var answers = await Task.WhenAll(SendAsync(first, HttpMethod.Post, approve), SendAsync(second, HttpMethod.Post, approve));
        Assert.Contains(answers, answer => answer.StatusCode == HttpStatusCode.OK);
        Assert.All(answers, answer => Assert.Contains(answer.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }));

        var history = await first.GetFromJsonAsync<List<SetpointHistoryView>>($"/api/v1/zones/{zoneId}/setpoints", Stop);
        Assert.Equal((25.5, "confirmed"), (Assert.Single(history!).CoolSetpoint, history![0].Status));
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(first, HttpMethod.Post, $"/api/v1/proposals/{diagnosed.Proposal.Id}/reject")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(agent, HttpMethod.Put, $"/api/v1/alarms/{alarm.Id}/diagnosis", Diagnosis(null))).StatusCode);
    }

    [Fact]
    public async Task Never_lets_the_agent_propose_an_unsafe_setpoint()
    {
        var (zoneId, controller) = await platform.NewZoneAsync(platform.North);
        var alarm = await platform.RaiseAlarmAsync(platform.North, zoneId, controller);
        using var agent = await platform.AsAsync(platform.North, Roles.Agent);
        foreach (object proposal in new object[]
        {
            new { action = "setpoint", coolSetpoint = 12, heatSetpoint = 10, reason = "x" }, new { action = "setpoint", reason = "no values" },
        })
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await SendAsync(agent, HttpMethod.Put, $"/api/v1/alarms/{alarm.Id}/diagnosis", Diagnosis(proposal))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(agent, HttpMethod.Put, $"/api/v1/alarms/{alarm.Id}/diagnosis",
            Diagnosis(new { action = "open-all-doors", reason = "x" }))).StatusCode);
    }

    [Fact]
    public async Task Creates_one_work_order_per_alarm_and_says_when_it_cannot()
    {
        var (zoneId, controller) = await platform.NewZoneAsync(platform.North);
        var alarm = await platform.RaiseAlarmAsync(platform.North, zoneId, controller);
        using var client = await platform.AsAsync(platform.North, Roles.Operator);

        platform.WorkOrders.Available = false;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await SendAsync(client, HttpMethod.Post, $"/api/v1/alarms/{alarm.Id}/work-order")).StatusCode);
        platform.WorkOrders.Available = true;

        var created = await ReadAsync<AlarmView>(await SendAsync(client, HttpMethod.Post, $"/api/v1/alarms/{alarm.Id}/work-order"));
        var again = await ReadAsync<AlarmView>(await SendAsync(client, HttpMethod.Post, $"/api/v1/alarms/{alarm.Id}/work-order"));
        Assert.NotNull(created.WorkOrder);
        Assert.Equal(created.WorkOrder, again.WorkOrder);
        Assert.StartsWith($"Zone {controller}: too warm", platform.WorkOrders.Orders[$"alarm-{alarm.Id}"].Title, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pages_through_alarms_without_gaps_while_new_ones_arrive()
    {
        var (zoneId, controller) = await platform.NewZoneAsync(platform.North);
        var start = DateTimeOffset.UtcNow.AddHours(-20);
        Reading[] Episode(int hour) => [.. Enumerable.Range(0, 20).Select(minute => Platform.Reading(controller, start.AddHours(hour).AddMinutes(minute), minute < 15 ? 27 : 23))];
        for (var hour = 0; hour < 7; hour++) await platform.Ingest.HandleAsync([Platform.Message(Platform.Gateway(platform.North), Episode(hour))], Stop);

        using var client = await platform.AsAsync(platform.North, Roles.Viewer);
        var seen = new List<long>();
        for (string? cursor = ""; cursor is not null;)
        {
            var page = await client.GetFromJsonAsync<AlarmPage>($"/api/v1/alarms?zoneId={zoneId}&state=all&limit=3&cursor={cursor}", Stop);
            seen.AddRange(page!.Items.Select(alarm => alarm.Id));
            cursor = page.Next;
            if (seen.Count == 3) await platform.Ingest.HandleAsync([Platform.Message(Platform.Gateway(platform.North), Episode(8))], Stop);
        }
        Assert.Equal(7, seen.Count);
        Assert.Equal(seen.Distinct().OrderDescending(), seen);
    }

    // ---- Commissioning

    [Fact]
    public async Task Turns_a_found_controller_into_a_zone_and_back()
    {
        var controller = (uint)Random.Shared.Next(10_000, 4_000_000);
        var gateway = Platform.Gateway(platform.North);
        var info = new ControllerInfo(controller, $"VAV-{controller}", "Plenum (simulated)", "PL-VAV1", "1.0.0", "10.0.0.5:47808");
        await platform.Ingest.HandleAsync([new(gateway, MessageBody.InventoryType, MessageBody.Pack(new Inventory([info]), MessageJson.Default.Inventory))], Stop);
        using var client = await platform.AsAsync(platform.North, Roles.Admin);
        async Task<ControllerView> Find() => (await client.GetFromJsonAsync<List<ControllerView>>("/api/v1/controllers", Stop))!.Single(row => row.Instance == controller);

        Assert.Equal((null, "PL-VAV1", "Tower"), ((await Find()).ZoneId, (await Find()).Model, (await Find()).SiteName));
        var request = new { gatewayId = gateway, controller, name = $"Lab {controller}", floor = "3" };
        var created = await SendAsync(client, HttpMethod.Post, "/api/v1/zones", request);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var zone = await ReadAsync<ZoneView>(created);
        Assert.Equal(zone.Id, (await Find()).ZoneId);
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(client, HttpMethod.Post, "/api/v1/zones", request with { name = "Another name" })).StatusCode);

        await platform.Ingest.HandleAsync([Platform.Message(gateway, Platform.Reading(controller, DateTimeOffset.UtcNow, 22))], Stop);
        Assert.Equal(22, (await client.GetFromJsonAsync<ZoneView>($"/api/v1/zones/{zone.Id}", Stop))!.Latest!.ZoneTemp);
        Assert.Equal("4", (await ReadAsync<ZoneView>(await SendAsync(client, HttpMethod.Patch, $"/api/v1/zones/{zone.Id}", new { floor = "4" }))).Floor);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(client, HttpMethod.Delete, $"/api/v1/zones/{zone.Id}")).StatusCode);
        Assert.Null((await Find()).ZoneId);
        Assert.True((await client.GetFromJsonAsync<List<GatewayView>>("/api/v1/gateways", Stop))!.Single().Online);
    }

    [Fact]
    public async Task Onboards_a_customer_again_without_changing_anything()
    {
        using var client = await platform.AsAsync(platform.South, Roles.Viewer);
        var before = await client.GetStringAsync("/api/v1/sites", Stop);
        await Setup.OnboardAsync(platform.SqlOwner, Platform.Customer(platform.South), "another password");
        Assert.Equal(before, await client.GetStringAsync("/api/v1/sites", Stop));
        await platform.SignInAsync(platform.South, Roles.Admin);  // The old password still works.
    }

    // ---- Live updates and pages

    [Fact]
    public async Task Sends_live_updates_to_the_right_tenant_only()
    {
        var (zoneId, controller) = await platform.NewZoneAsync(platform.North);
        ConcurrentQueue<ZoneView> north = new(), south = new();
        await using var northHub = await ConnectAsync(platform.North, north);
        await using var southHub = await ConnectAsync(platform.South, south);

        for (var i = 0; i < 20 && !north.Any(zone => zone.Id == zoneId); i++)
        {
            await platform.Ingest.HandleAsync([Platform.Message(Platform.Gateway(platform.North), Platform.Reading(controller, DateTimeOffset.UtcNow, 22 + i * 0.1))], Stop);
            await Task.Delay(500, Stop);
        }
        Assert.Contains(north, zone => zone.Id == zoneId && zone.Online);
        Assert.DoesNotContain(south, zone => zone.Id == zoneId);
    }

    [Fact]
    public async Task Ends_the_live_connection_of_a_disabled_user()
    {
        var west = $"west-{Guid.NewGuid():N}"[..12];
        await Setup.OnboardAsync(platform.SqlOwner, Platform.Customer(west), Platform.Password);
        await using var hub = await ConnectAsync(west, new());
        var closed = new TaskCompletionSource();
        hub.Closed += _ =>
        {
            closed.TrySetResult();
            return Task.CompletedTask;
        };
        await using var connection = await Sql.OpenAsync(platform.SqlService, west, Stop);
        await using var disable = Sql.Command(connection, "UPDATE dbo.Users SET Disabled = 1;");
        await disable.ExecuteNonQueryAsync(Stop);
        await closed.Task.WaitAsync(AccountCheck.CacheTime + TimeSpan.FromSeconds(10), Stop);
    }

    [Fact]
    public async Task Sends_strict_security_headers()
    {
        using var client = platform.Anonymous();
        var headers = (await client.GetAsync("/healthz", Stop)).Headers;
        Assert.Contains("default-src 'self'", headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'none'", headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
        Assert.Equal("nosniff", headers.GetValues("X-Content-Type-Options").Single());
        Assert.False(headers.Contains("Server"));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/readyz", Stop)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/openapi/v1.json", Stop)).StatusCode);
    }

    // ---- Helpers

    private async Task<HubConnection> ConnectAsync(string tenant, ConcurrentQueue<ZoneView> zones)
    {
        var (_, session) = await platform.SignInAsync(tenant, Roles.Viewer);
        var connection = new HubConnectionBuilder().WithUrl("http://localhost/hubs/live", options =>
        {
            options.AccessTokenProvider = () => Task.FromResult<string?>(session.Token);
            options.HttpMessageHandlerFactory = _ => platform.HttpHandler;
            options.Transports = HttpTransportType.LongPolling;  // The in-memory test server has no web sockets.
        }).Build();
        connection.On<List<ZoneView>>("zones", changed => changed.ForEach(zones.Enqueue));
        await connection.StartAsync(Stop);
        return connection;
    }

    private static object Diagnosis(object? proposal) => new
    {
        cause = "setpoint_too_low", confidence = 0.8, summary = "The setpoint is lower than the supply air can reach.",
        evidence = new[] { "The damper has been fully open for 40 minutes." }, proposal,
    };

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object? body = null, Guid? key = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body);
        if (path.EndsWith("/setpoint", StringComparison.Ordinal)) request.Headers.Add("Idempotency-Key", $"{key ?? Guid.NewGuid()}");
        return await client.SendAsync(request, Stop);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Stop)}");
        return (await response.Content.ReadFromJsonAsync<T>(Stop))!;
    }
}

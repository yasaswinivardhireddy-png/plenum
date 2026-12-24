extern alias Ingest;

using System.Net.Http.Json;
using Ingest::Plenum.Ingest;
using Microsoft.Data.SqlClient;
using Plenum.Api;
using Plenum.Data;

namespace Plenum.IntegrationTests;

public sealed class IngestTests(Platform platform)
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Counts_every_reading_once_however_often_it_arrives()
    {
        var (zoneId, controller) = await platform.NewZoneAsync(platform.North);
        var start = DateTimeOffset.UtcNow.AddMinutes(-30);
        var messages = Enumerable.Range(0, 180).Select(i => Platform.Message(Platform.Gateway(platform.North), Platform.Reading(controller, start.AddSeconds(i * 10), i < 90 ? 26.5 : 23))).ToList();

        await platform.Ingest.HandleAsync(messages, Stop);
        await platform.Ingest.HandleAsync(messages[40..140], Stop);  // As after a crash: a part of the stream comes again,
        await platform.Ingest.HandleAsync([.. messages[100..].AsEnumerable().Reverse()], Stop);  // even in another order.

        using var client = await platform.AsAsync(platform.North, Roles.Viewer);
        var history = await client.GetFromJsonAsync<List<Point>>($"/api/v1/zones/{zoneId}/telemetry?points=2000", Stop);
        Assert.Equal(180, history!.Count);
        Assert.Equal(history.OrderBy(point => point.At), history);
        var alarm = Assert.Single((await client.GetFromJsonAsync<AlarmPage>($"/api/v1/alarms?zoneId={zoneId}&state=all", Stop))!.Items);
        Assert.NotNull(alarm.ClearedAt);
        var zone = await client.GetFromJsonAsync<ZoneView>($"/api/v1/zones/{zoneId}", Stop);
        Assert.Equal((true, 23, 0), (zone!.Online, zone.Latest!.ZoneTemp, zone.OpenAlarms));
    }

    [Fact]
    public async Task Decides_by_the_gateway_whose_reading_it_is()
    {
        var (northZone, controller) = await platform.NewZoneAsync(platform.North);
        // The south gateway claims to have a controller that belongs to north.
        await platform.Ingest.HandleAsync([Platform.Message(Platform.Gateway(platform.South), Platform.Reading(controller, DateTimeOffset.UtcNow, 40))], Stop);
        await platform.Ingest.HandleAsync([Platform.Message("gw-nobody", Platform.Reading(controller, DateTimeOffset.UtcNow, 40))], Stop);

        using var client = await platform.AsAsync(platform.North, Roles.Viewer);
        Assert.Null((await client.GetFromJsonAsync<ZoneView>($"/api/v1/zones/{northZone}", Stop))!.Latest);
    }

    [Fact]
    public async Task Skips_broken_messages_without_losing_the_good_ones()
    {
        var (zoneId, controller) = await platform.NewZoneAsync(platform.North);
        var gateway = Platform.Gateway(platform.North);
        await platform.Ingest.HandleAsync(
        [
            new IncomingMessage(gateway, "telemetry", new byte[] { 1, 2, 3 }),
            new IncomingMessage(gateway, "surprise", new byte[] { 1 }),
            Platform.Message(gateway, Platform.Reading(controller, DateTimeOffset.UtcNow.AddDays(400), 99)),
            Platform.Message(gateway, Platform.Reading(controller, DateTimeOffset.UtcNow, 22.5)),
        ], Stop);

        using var client = await platform.AsAsync(platform.North, Roles.Viewer);
        Assert.Equal(22.5, (await client.GetFromJsonAsync<ZoneView>($"/api/v1/zones/{zoneId}", Stop))!.Latest!.ZoneTemp);
    }

    [Fact]
    public async Task Raises_and_clears_an_alarm_for_a_silent_zone()
    {
        var (zoneId, controller) = await platform.NewZoneAsync(platform.North);
        var gateway = Platform.Gateway(platform.North);
        await platform.Ingest.HandleAsync([Platform.Message(gateway, Platform.Reading(controller, DateTimeOffset.UtcNow.AddMinutes(-5), 23))], Stop);
        await platform.OfflineMonitor.CheckAsync(Stop);
        await platform.OfflineMonitor.CheckAsync(Stop);

        using var client = await platform.AsAsync(platform.North, Roles.Viewer);
        var alarm = Assert.Single((await client.GetFromJsonAsync<AlarmPage>($"/api/v1/alarms?zoneId={zoneId}", Stop))!.Items);
        Assert.Equal(("offline", "high"), (alarm.Kind, alarm.Severity));
        Assert.False((await client.GetFromJsonAsync<ZoneView>($"/api/v1/zones/{zoneId}", Stop))!.Online);

        await platform.Ingest.HandleAsync([Platform.Message(gateway, Platform.Reading(controller, DateTimeOffset.UtcNow, 23))], Stop);
        Assert.Empty((await client.GetFromJsonAsync<AlarmPage>($"/api/v1/alarms?zoneId={zoneId}", Stop))!.Items);
    }
}

/// <summary>What SQL Server refuses by itself, whatever the application does.</summary>
public sealed class DatabaseTests(Platform platform)
{
    private const int BlockedByPolicy = 33504, ReadOnlyContext = 15664, AppendOnly = 37359, NoPermission = 229;
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_query_without_a_filter_returns_one_tenant_only()
    {
        await using var north = await Sql.OpenAsync(platform.SqlService, platform.North, Stop);
        foreach (var table in new[] { "Tenants", "Users", "Sites", "Zones", "AuditLog" })
        {
            Assert.True(await ScalarAsync(north, $"SELECT COUNT(*) FROM dbo.{table}") > 0, table);
            Assert.Equal(0, await ScalarAsync(north, $"SELECT COUNT(*) FROM dbo.{table} WHERE TenantId <> '{platform.North}'"));
        }

        await using var nobody = new SqlConnection(platform.SqlService);
        await nobody.OpenAsync(Stop);
        Assert.Equal(0, await ScalarAsync(nobody, "SELECT COUNT(*) FROM dbo.Zones"));
    }

    [Fact]
    public async Task A_connection_can_neither_write_to_nor_switch_to_another_tenant()
    {
        await using var north = await Sql.OpenAsync(platform.SqlService, platform.North, Stop);
        Assert.Equal(BlockedByPolicy, await ErrorAsync(north, $"INSERT dbo.Sites (TenantId, Name, City) VALUES ('{platform.South}', N'x', N'x')"));
        Assert.Equal(BlockedByPolicy, await ErrorAsync(north, $"UPDATE dbo.Users SET TenantId = '{platform.South}'"));
        Assert.Equal(ReadOnlyContext, await ErrorAsync(north, $"EXEC sys.sp_set_session_context N'tenant', '{platform.South}'"));
    }

    [Fact]
    public async Task The_audit_log_can_be_extended_but_not_changed()
    {
        await using var north = await Sql.OpenAsync(platform.SqlOwner, platform.North, Stop);
        Assert.Equal(AppendOnly, await ErrorAsync(north, "UPDATE dbo.AuditLog SET Actor = N'somebody else'"));
        Assert.Equal(AppendOnly, await ErrorAsync(north, "DELETE dbo.AuditLog"));
    }

    [Fact]
    public async Task The_services_cannot_change_the_rules()
    {
        Assert.SkipWhen(platform.SqlService == platform.SqlOwner, "LocalDB has no SQL logins. CI runs this against SQL Server.");
        await using var north = await Sql.OpenAsync(platform.SqlService, platform.North, Stop);
        Assert.NotEqual(0, await ErrorAsync(north, "ALTER SECURITY POLICY security.TenantIsolation WITH (STATE = OFF)"));
        Assert.Equal(NoPermission, await ErrorAsync(north, "SELECT COUNT(*) FROM dbo.Logins"));
        Assert.Equal(NoPermission, await ErrorAsync(north, "SELECT COUNT(*) FROM dbo.Gateways"));
        Assert.Equal(NoPermission, await ErrorAsync(north, "DELETE dbo.Alarms"));
    }

    private static async Task<int> ScalarAsync(SqlConnection connection, string sql)
    {
        await using var command = Sql.Command(connection, sql);
        return (int)(await command.ExecuteScalarAsync(Stop))!;
    }

    private static async Task<int> ErrorAsync(SqlConnection connection, string sql)
    {
        try
        {
            await using var command = Sql.Command(connection, sql);
            await command.ExecuteNonQueryAsync(Stop);
            return 0;
        }
        catch (SqlException e)
        {
            return e.Number;
        }
    }
}

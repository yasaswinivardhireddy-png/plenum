using System.Collections.Concurrent;
using Plenum.Data;

namespace Plenum.Ingest;

/// <summary>Whose gateway it is, and which zone each of its controllers serves.</summary>
public sealed record GatewayInfo(string TenantId, int SiteId, IReadOnlyDictionary<uint, int> Zones);

/// <summary>
/// Looks up gateways in SQL Server. The tenant of a message always comes from here and never from the message itself, so
/// a gateway that has been tampered with can only write to its own tenant.
/// </summary>
public sealed class GatewayDirectory(string connectionString, TimeProvider clock)
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(10);
    private readonly ConcurrentDictionary<string, (GatewayInfo? Info, DateTimeOffset LoadedAt)> cache = new();

    public async Task<GatewayInfo?> FindAsync(string gatewayId, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        if (cache.TryGetValue(gatewayId, out var known) && now - known.LoadedAt < MaxAge) return known.Info;
        var info = await LoadAsync(gatewayId, stop);
        cache[gatewayId] = (info, now);
        return info;
    }

    private async Task<GatewayInfo?> LoadAsync(string gatewayId, CancellationToken stop)
    {
        string tenantId;
        int siteId;
        await using (var connection = new Microsoft.Data.SqlClient.SqlConnection(connectionString))
        {
            await connection.OpenAsync(stop);
            await using var find = Sql.Command(connection, "EXEC dbo.FindTenantOfGateway @gateway;", ("@gateway", gatewayId));
            await using var found = await find.ExecuteReaderAsync(stop);
            if (!await found.ReadAsync(stop)) return null;
            (tenantId, siteId) = (found.GetString(0), found.GetInt32(1));
        }

        await using var tenant = await Sql.OpenAsync(connectionString, tenantId, stop);
        await using var list = Sql.Command(tenant, "SELECT Controller, ZoneId FROM dbo.Zones WHERE GatewayId = @gateway;", ("@gateway", gatewayId));
        await using var rows = await list.ExecuteReaderAsync(stop);
        var zones = new Dictionary<uint, int>();
        while (await rows.ReadAsync(stop)) zones[(uint)rows.GetInt64(0)] = rows.GetInt32(1);
        return new GatewayInfo(tenantId, siteId, zones);
    }
}

public sealed class AlarmStore(string connectionString)
{
    public async Task ApplyAsync(string tenantId, IReadOnlyCollection<(int ZoneId, AlarmChange Change)> changes, CancellationToken stop)
    {
        if (changes.Count == 0) return;
        await using var connection = await Sql.OpenAsync(connectionString, tenantId, stop);
        foreach (var (zoneId, change) in changes)
        {
            await using var command = change.Detail is null
                ? Sql.Command(connection, "EXEC dbo.ClearAlarm @zone, @kind, @at;",
                    ("@zone", zoneId), ("@kind", change.Kind), ("@at", change.At.UtcDateTime))
                : Sql.Command(connection, "EXEC dbo.RaiseAlarm @zone, @kind, @severity, @detail, @at;",
                    ("@zone", zoneId), ("@kind", change.Kind), ("@severity", change.Severity), ("@detail", change.Detail),
                    ("@at", change.At.UtcDateTime));
            await command.ExecuteNonQueryAsync(stop);
        }
    }
}

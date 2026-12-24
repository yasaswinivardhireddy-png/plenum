using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Plenum.Contracts;
using Plenum.Data;

namespace Plenum.Api.Services;

public sealed class LiveOptions
{
    /// <summary>A zone or gateway without news for this long is shown as offline.</summary>
    public TimeSpan OfflineAfter { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>How often open dashboards are checked for users who have been disabled or changed.</summary>
    public TimeSpan CheckAccountsEvery { get; set; } = TimeSpan.FromSeconds(15);
}

/// <summary>Combines what SQL Server knows about zones with their current state.</summary>
public sealed class ZoneReader(PlenumDb db, StateStore states, ITenant tenant, IOptions<LiveOptions> options, TimeProvider clock)
{
    public Task<IReadOnlyList<ZoneView>> AllAsync(int? siteId, CancellationToken stop) =>
        ReadAsync(db.Zones.Where(zone => siteId == null || zone.SiteId == siteId), stop);

    public Task<IReadOnlyList<ZoneView>> SomeAsync(IReadOnlyCollection<int> zoneIds, CancellationToken stop) =>
        ReadAsync(db.Zones.Where(zone => zoneIds.Contains(zone.ZoneId)), stop);

    public async Task<ZoneView> OneAsync(int zoneId, CancellationToken stop) =>
        (await SomeAsync([zoneId], stop)).SingleOrDefault() ?? throw ProblemException.NotFound($"Zone {zoneId}");

    public bool IsOnline(DateTimeOffset? lastSeen) => clock.GetUtcNow() - lastSeen < options.Value.OfflineAfter;

    private async Task<IReadOnlyList<ZoneView>> ReadAsync(IQueryable<Zone> query, CancellationToken stop)
    {
        var zones = await query.AsNoTracking().OrderBy(zone => zone.Site.Name).ThenBy(zone => zone.Floor).ThenBy(zone => zone.Name)
            .Select(zone => new { Zone = zone, SiteName = zone.Site.Name, OpenAlarms = zone.Alarms.Count(alarm => alarm.ClearedAt == null) })
            .ToListAsync(stop);
        var current = (await states.ZonesAsync(tenant.Id, zones.Select(row => row.Zone.ZoneId), stop)).ToDictionary(state => state.ZoneId);
        return [.. zones.Select(row =>
        {
            var state = current.GetValueOrDefault(row.Zone.ZoneId);
            return new ZoneView(row.Zone.ZoneId, row.Zone.SiteId, row.SiteName, row.Zone.Name, row.Zone.Floor, row.Zone.Controller,
                row.Zone.GatewayId, IsOnline(state?.At), state?.At, row.OpenAlarms, state is null ? null : Point.From(state.Latest));
        })];
    }
}

public static class History
{
    /// <summary>Averages readings into at most <paramref name="points"/> evenly spaced buckets. Empty buckets are left out.</summary>
    public static IReadOnlyList<Point> Average(IReadOnlyList<Reading> readings, DateTimeOffset from, DateTimeOffset to, int points)
    {
        if (readings.Count <= points) return [.. readings.Select(Point.From)];
        var width = (to - from) / points;
        return [.. readings.GroupBy(reading => Math.Min((int)((reading.At - from) / width), points - 1)).OrderBy(bucket => bucket.Key).Select(bucket =>
        {
            double Mean(Func<Reading, double> value) => Math.Round(bucket.Average(value), 2);
            var last = bucket.Last();
            return new Point(from + width * (bucket.Key + 0.5), Mean(r => r.ZoneTemp), last.CoolSetpoint, last.HeatSetpoint, Mean(r => r.Airflow),
                Mean(r => r.Damper), Mean(r => r.Reheat), Mean(r => r.DischargeTemp), Mean(r => r.SupplyTemp), last.Occupied);
        })];
    }
}

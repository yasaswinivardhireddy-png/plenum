using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Plenum.Api.Security;
using Plenum.Api.Services;
using Plenum.Data;

namespace Plenum.Api.Live;

/// <summary>The open dashboards. Nothing is looked up for a tenant that nobody is watching.</summary>
public sealed class Audience
{
    private readonly ConcurrentDictionary<string, HubCallerContext> connections = new();

    public ICollection<HubCallerContext> Connections => connections.Values;
    public IEnumerable<string> Tenants => connections.Values.Select(TenantOf).Distinct();
    public static string TenantOf(HubCallerContext connection) => connection.User!.FindFirst(PlenumClaims.Tenant)!.Value;
    public void Add(HubCallerContext connection) => connections[connection.ConnectionId] = connection;
    public void Remove(HubCallerContext connection) => connections.TryRemove(connection.ConnectionId, out _);
}

public sealed class LiveHub(Audience audience) : Hub
{
    public override async Task OnConnectedAsync()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, Audience.TenantOf(Context));
        audience.Add(Context);
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        audience.Remove(Context);
        return Task.CompletedTask;
    }
}
/// <summary>Sends changed zones and alarms to the open dashboards, once per second at most.</summary>
public sealed partial class LivePublisher(IServiceScopeFactory scopes, IHubContext<LiveHub> hub, Audience audience, AccountCheck accounts,
    IOptions<LiveOptions> options, TimeProvider clock, ILogger<LivePublisher> log) : BackgroundService
{
    // The clocks of the services differ a little, so every look goes back two seconds. What was sent already is skipped.
    private static readonly TimeSpan Overlap = TimeSpan.FromSeconds(2);
    private readonly Dictionary<(string Tenant, string Item), DateTimeOffset> sent = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var lastCheck = clock.GetUtcNow();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            if (clock.GetUtcNow() - lastCheck >= options.Value.CheckAccountsEvery)
            {
                lastCheck = clock.GetUtcNow();
                await CloseEndedAccountsAsync(stoppingToken);
            }
            foreach (var tenantId in audience.Tenants)
            {
                try
                {
                    await PublishAsync(tenantId, stoppingToken);
                }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested)
                {
                    LogFailed(e, tenantId);
                }
            }
            var old = clock.GetUtcNow() - Overlap * 5;
            foreach (var item in sent.Where(entry => entry.Value < old).Select(entry => entry.Key).ToList()) sent.Remove(item);
        }
    }

    // An open connection is not a request, so nobody else would notice that its user has been disabled.
    private async Task CloseEndedAccountsAsync(CancellationToken stop)
    {
        foreach (var connection in audience.Connections)
        {
            try
            {
                if (!await accounts.IsCurrentAsync(connection.User!, stop)) connection.Abort();
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                LogFailed(e, Audience.TenantOf(connection));
            }
        }
    }

    private async Task PublishAsync(string tenantId, CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<RequestTenant>().Use(tenantId);
        var since = clock.GetUtcNow() - Overlap;

        var changed = await scope.ServiceProvider.GetRequiredService<StateStore>().ZonesChangedSinceAsync(tenantId, since, stop);
        var zoneIds = changed.Where(zone => IsNew(tenantId, $"zone {zone.ZoneId}", zone.UpdatedAt)).Select(zone => zone.ZoneId).ToList();
        if (zoneIds.Count > 0)
            await hub.Clients.Group(tenantId).SendAsync("zones", await scope.ServiceProvider.GetRequiredService<ZoneReader>().SomeAsync(zoneIds, stop), stop);

        var db = scope.ServiceProvider.GetRequiredService<PlenumDb>();
        var alarms = await db.Alarms.AsNoTracking().Include(alarm => alarm.Zone.Site).Include(alarm => alarm.Proposal)
            .Where(alarm => alarm.UpdatedAt > since.UtcDateTime).ToListAsync(stop);
        foreach (var alarm in alarms.Where(alarm => IsNew(tenantId, $"alarm {alarm.AlarmId}", alarm.UpdatedAt)))
            await hub.Clients.Group(tenantId).SendAsync("alarm", AlarmService.View(alarm), stop);
    }

    private bool IsNew(string tenantId, string item, DateTimeOffset updatedAt)
    {
        if (sent.TryGetValue((tenantId, item), out var last) && last >= updatedAt) return false;
        sent[(tenantId, item)] = updatedAt;
        return true;
    }

    [LoggerMessage(LogLevel.Warning, "Could not send live updates to {Tenant}")]
    private partial void LogFailed(Exception exception, string tenant);
}

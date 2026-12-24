using Microsoft.Extensions.Options;
using Plenum.Contracts;
using Plenum.Data;

namespace Plenum.Ingest;

public sealed record IncomingMessage(string? GatewayId, string? Type, ReadOnlyMemory<byte> Body);

/// <summary>
/// Stores a batch of messages. The caller confirms the batch only afterwards, so after a crash the same messages come
/// again. Every write here can therefore be repeated without changing the result: that is what makes each reading count
/// exactly once.
/// </summary>
public sealed partial class MessageHandler(
    GatewayDirectory gateways, TelemetryStore telemetry, StateStore states, AlarmStore alarms, IOptions<ComfortOptions> comfort,
    TimeProvider clock, ILogger<MessageHandler> log)
{
    private static readonly TimeSpan ClockTolerance = TimeSpan.FromMinutes(5);

    public Task HandleAsync(IReadOnlyList<IncomingMessage> messages, CancellationToken stop) => Parallel.ForEachAsync(
        messages.GroupBy(message => message.GatewayId ?? ""), new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = stop },
        async (group, token) =>
        {
            if (await gateways.FindAsync(group.Key, token) is { } gateway) await HandleGatewayAsync(group.Key, gateway, group, token);
            else LogUnknownGateway(group.Key, group.Count());
        });

    private async Task HandleGatewayAsync(string gatewayId, GatewayInfo gateway, IEnumerable<IncomingMessage> messages, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        var readings = new List<(int ZoneId, Reading Reading)>();
        foreach (var message in messages)
        {
            try
            {
                if (message.Type == MessageBody.TelemetryType)
                    readings.AddRange(Readings(gateway, MessageBody.Unpack(message.Body, MessageJson.Default.Telemetry), now));
                else if (message.Type == MessageBody.InventoryType)
                    await states.SaveControllersAsync(gateway.TenantId, gatewayId, MessageBody.Unpack(message.Body, MessageJson.Default.Inventory), now, stop);
                else
                    throw new InvalidDataException($"Unknown message type '{message.Type}'.");
            }
            catch (InvalidDataException e)
            {
                LogInvalid(gatewayId, e.Message);  // Skipped: repeating a broken message would block everything behind it.
            }
        }

        // The order matters. The state is saved last, because it decides whether a repeated reading is looked at again.
        await telemetry.WriteAsync(gateway.TenantId, gateway.SiteId, readings, stop);
        var (newStates, changes) = await EvaluateAsync(gateway.TenantId, readings, now, stop);
        await alarms.ApplyAsync(gateway.TenantId, changes, stop);
        await states.SaveZonesAsync(newStates, stop);
        await states.SaveGatewayAsync(new GatewayState { Id = gatewayId, TenantId = gateway.TenantId, LastSeen = now }, stop);
    }

    private static IEnumerable<(int, Reading)> Readings(GatewayInfo gateway, Telemetry message, DateTimeOffset now)
    {
        foreach (var reading in message.Readings)
        {
            if (!gateway.Zones.TryGetValue(reading.Controller, out var zoneId)) continue;  // Not assigned to a zone yet.
            // A reading from the future would count as the newest one until that day comes.
            if (reading.At > now + ClockTolerance) throw new InvalidDataException($"The reading is from the future ({reading.At:O}).");
            yield return (zoneId, reading);
        }
    }

    private async Task<(List<ZoneState>, List<(int, AlarmChange)>)> EvaluateAsync(
        string tenantId, List<(int ZoneId, Reading Reading)> readings, DateTimeOffset now, CancellationToken stop)
    {
        var known = (await states.ZonesAsync(tenantId, readings.Select(row => row.ZoneId).Distinct(), stop)).ToDictionary(state => state.ZoneId);
        var newStates = new List<ZoneState>();
        var changes = new List<(int, AlarmChange)>();
        foreach (var zone in readings.GroupBy(row => row.ZoneId, row => row.Reading))
        {
            var before = known.GetValueOrDefault(zone.Key);
            var state = before;
            foreach (var reading in zone.OrderBy(reading => reading.At))
            {
                if (reading.At <= state?.At) continue;
                (state, var zoneChanges) = ComfortRules.Apply(state, tenantId, zone.Key, reading, comfort.Value, now);
                changes.AddRange(zoneChanges.Select(change => (zone.Key, change)));
            }
            if (state is not null && state != before) newStates.Add(state);
        }
        return (newStates, changes);
    }

    [LoggerMessage(LogLevel.Warning, "Ignored {Count} messages of the unknown gateway '{Gateway}'")]
    private partial void LogUnknownGateway(string gateway, int count);

    [LoggerMessage(LogLevel.Warning, "Skipped a broken message of {Gateway}: {Reason}")]
    private partial void LogInvalid(string gateway, string reason);
}

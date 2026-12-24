using System.Collections.Concurrent;
using System.IO.BACnet;
using Microsoft.Extensions.Options;
using Plenum.Contracts;

namespace Plenum.Edge;

/// <summary>The controllers of one building.</summary>
public interface IBuildingNetwork
{
    IReadOnlyCollection<uint> Controllers { get; }

    Task<Inventory> DiscoverAsync(CancellationToken stop);

    /// <summary>Reads one controller. Returns null when it does not answer.</summary>
    Task<Reading?> ReadAsync(uint controller, CancellationToken stop);

    /// <exception cref="CommandRefusedException">The controller is unknown, silent, or did not take the values.</exception>
    Task<SetpointResult> WriteSetpointsAsync(SetpointCommand command, CancellationToken stop);
}

public sealed class CommandRefusedException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Talks BACnet/IP, the standard protocol of building equipment, to the controllers.</summary>
public sealed class BacnetNetwork : IBuildingNetwork, IDisposable
{
    // Priority 8 is "manual operator": it overrides schedules, but not life safety.
    private const byte OperatorPriority = 8;
    private const int BacnetPort = 47808;

    private static readonly BacnetObjectId
        ZoneTemp = new(BacnetObjectTypes.OBJECT_ANALOG_INPUT, 1),
        DischargeTemp = new(BacnetObjectTypes.OBJECT_ANALOG_INPUT, 2),
        SupplyTemp = new(BacnetObjectTypes.OBJECT_ANALOG_INPUT, 3),
        Airflow = new(BacnetObjectTypes.OBJECT_ANALOG_INPUT, 4),
        Damper = new(BacnetObjectTypes.OBJECT_ANALOG_OUTPUT, 1),
        Reheat = new(BacnetObjectTypes.OBJECT_ANALOG_OUTPUT, 2),
        CoolSetpoint = new(BacnetObjectTypes.OBJECT_ANALOG_VALUE, 1),
        HeatSetpoint = new(BacnetObjectTypes.OBJECT_ANALOG_VALUE, 2),
        Occupied = new(BacnetObjectTypes.OBJECT_BINARY_VALUE, 1);

    private static readonly BacnetPropertyReference PresentValue =
        new((uint)BacnetPropertyIds.PROP_PRESENT_VALUE, uint.MaxValue);

    private static readonly List<BacnetReadAccessSpecification> AllPoints =
        [.. new[] { ZoneTemp, DischargeTemp, SupplyTemp, Airflow, Damper, Reheat, CoolSetpoint, HeatSetpoint, Occupied }
            .Select(point => new BacnetReadAccessSpecification(point, [PresentValue]))];

    private readonly BacnetClient client;
    private readonly List<BacnetAddress> targets;
    private readonly ConcurrentDictionary<uint, BacnetAddress> addresses = new();
    private readonly ConcurrentDictionary<uint, ControllerInfo> details = new();
    private readonly TimeProvider clock;

    public BacnetNetwork(IOptions<EdgeOptions> options, TimeProvider clock)
    {
        this.clock = clock;
        targets = [.. options.Value.Targets.Select(target => new BacnetAddress(BacnetAddressTypes.IP, target))];
        client = new BacnetClient(
            new BacnetIpUdpProtocolTransport(BacnetPort, localEndpointIp: options.Value.LocalAddress), timeout: 1000, retries: 2);
        client.OnIam += (_, address, instance, _, _, _) => addresses[instance] = address;
        client.Start();
    }

    public IReadOnlyCollection<uint> Controllers => [.. addresses.Keys];

    public async Task<Inventory> DiscoverAsync(CancellationToken stop)
    {
        client.WhoIs();
        foreach (var target in targets) client.WhoIs(receiver: target);
        await Task.Delay(TimeSpan.FromSeconds(1), stop);

        await Parallel.ForEachAsync(addresses, Limit(stop), async (found, _) =>
        {
            if (details.TryGetValue(found.Key, out var known) && known.Address == found.Value.ToString()) return;
            if (await Task.Run(() => Describe(found.Key, found.Value), stop) is { } info) details[found.Key] = info;
        });
        return new Inventory([.. details.Values.OrderBy(info => info.Instance)]);
    }

    public Task<Reading?> ReadAsync(uint controller, CancellationToken stop) => Task.Run(() =>
    {
        if (!addresses.TryGetValue(controller, out var address)) return null;
        if (!client.ReadPropertyMultipleRequest(address, AllPoints, out var results)) return null;
        var values = results
            .Where(result => result.values[0].value is [{ Value: not BacnetError }])
            .ToDictionary(result => result.objectIdentifier, result => Convert.ToDouble(result.values[0].value[0].Value, null));
        // Two decimals are more than the sensors can do, and they keep messages small.
        double Value(BacnetObjectId point) => Math.Round(values[point], 2);
        return values.Count < AllPoints.Count
            ? null
            : new Reading(controller, clock.GetUtcNow(), Value(ZoneTemp), Value(DischargeTemp), Value(SupplyTemp), Value(Airflow),
                Value(Damper), Value(Reheat), Value(CoolSetpoint), Value(HeatSetpoint), values[Occupied] != 0);
    }, stop);

    public async Task<SetpointResult> WriteSetpointsAsync(SetpointCommand command, CancellationToken stop)
    {
        if (!addresses.TryGetValue(command.Controller, out var address))
            throw new CommandRefusedException($"Controller {command.Controller} is not on this building network.");
        var before = await ReadAsync(command.Controller, stop)
            ?? throw new CommandRefusedException($"Controller {command.Controller} does not answer.");

        await Task.Run(() =>
        {
            try
            {
                Write(address, command.CoolSetpoint, command.HeatSetpoint, before.HeatSetpoint);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Half a change is worse than none: put the old pair back.
                Write(address, before.CoolSetpoint, before.HeatSetpoint, before.HeatSetpoint);
                throw new CommandRefusedException($"Controller {command.Controller} refused the change: {e.Message}", e);
            }
        }, stop);

        var after = await ReadAsync(command.Controller, stop)
            ?? throw new CommandRefusedException($"Controller {command.Controller} stopped answering after the change.");
        if (Math.Abs(after.CoolSetpoint - command.CoolSetpoint) > 0.05 || Math.Abs(after.HeatSetpoint - command.HeatSetpoint) > 0.05)
            throw new CommandRefusedException("A setting with higher priority keeps the controller on its old setpoints.");
        return new SetpointResult(after.CoolSetpoint, after.HeatSetpoint);
    }

    public void Dispose() => client.Dispose();

    internal static ParallelOptions Limit(CancellationToken stop) => new() { MaxDegreeOfParallelism = 8, CancellationToken = stop };

    // Moves the setpoint that is in the way first, so that heating and cooling never overlap in between.
    private void Write(BacnetAddress address, double cool, double heat, double currentHeat)
    {
        (BacnetObjectId Point, double Value)[] changes = [(CoolSetpoint, cool), (HeatSetpoint, heat)];
        foreach (var (point, value) in heat < currentHeat ? changes.Reverse() : changes)
        {
            var accepted = client.WritePropertyRequest(address, point, BacnetPropertyIds.PROP_PRESENT_VALUE,
                [new BacnetValue(BacnetApplicationTags.BACNET_APPLICATION_TAG_REAL, (float)value)], priority: OperatorPriority);
            if (!accepted) throw new TimeoutException("no answer");
        }
    }

    private ControllerInfo? Describe(uint instance, BacnetAddress address)
    {
        var device = new BacnetObjectId(BacnetObjectTypes.OBJECT_DEVICE, instance);
        string? Text(BacnetPropertyIds property) =>
            client.ReadPropertyRequest(address, device, property, out var values) ? values[0].Value?.ToString() : null;

        var name = Text(BacnetPropertyIds.PROP_OBJECT_NAME);
        return name is null
            ? null
            : new ControllerInfo(instance, name, Text(BacnetPropertyIds.PROP_VENDOR_NAME) ?? "unknown",
                Text(BacnetPropertyIds.PROP_MODEL_NAME) ?? "unknown", Text(BacnetPropertyIds.PROP_FIRMWARE_REVISION) ?? "unknown",
                address.ToString());
    }
}

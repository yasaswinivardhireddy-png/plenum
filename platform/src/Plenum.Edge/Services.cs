using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Plenum.Contracts;

namespace Plenum.Edge;

/// <summary>Reads every controller on a fixed schedule and puts the readings into the outbox.</summary>
public sealed partial class Poller(
    IBuildingNetwork network, Outbox outbox, IOptions<EdgeOptions> options, ILogger<Poller> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var discovery = DiscoverForeverAsync(stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.PollSeconds));
        do
        {
            await PollAsync(network.Controllers, stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
        await discovery;
    }

    /// <summary>Changes the setpoints and reports the new state at once instead of at the next round.</summary>
    public async Task<SetpointResult> ChangeSetpointsAsync(SetpointCommand command, CancellationToken stop)
    {
        var result = await network.WriteSetpointsAsync(command, stop);
        await PollAsync([command.Controller], stop);
        return result;
    }

    private async Task PollAsync(IReadOnlyCollection<uint> controllers, CancellationToken stop)
    {
        if (controllers.Count == 0) return;
        var readings = new ConcurrentBag<Reading>();
        await Parallel.ForEachAsync(controllers, BacnetNetwork.Limit(stop), async (controller, token) =>
        {
            if (await network.ReadAsync(controller, token) is { } reading) readings.Add(reading);
        });
        if (readings.Count < controllers.Count) LogSilent(controllers.Count - readings.Count, controllers.Count);
        if (!readings.IsEmpty)
            Store(MessageBody.TelemetryType, MessageBody.Pack(new Telemetry([.. readings]), MessageJson.Default.Telemetry));
    }

    private async Task DiscoverForeverAsync(CancellationToken stop)
    {
        // A new building starts empty, so look often until something answers.
        while (!stop.IsCancellationRequested)
        {
            var inventory = await network.DiscoverAsync(stop);
            if (inventory.Controllers.Count > 0)
                Store(MessageBody.InventoryType, MessageBody.Pack(inventory, MessageJson.Default.Inventory));
            await Task.Delay(TimeSpan.FromSeconds(inventory.Controllers.Count > 0 ? options.Value.DiscoverySeconds : 3), stop);
        }
    }

    private void Store(string type, byte[] body)
    {
        var dropped = outbox.Add(type, body);
        if (dropped > 0) LogDropped(dropped);
    }

    [LoggerMessage(LogLevel.Warning, "{Silent} of {Total} controllers did not answer")]
    private partial void LogSilent(int silent, int total);

    [LoggerMessage(LogLevel.Error, "The outbox is full: dropped the {Count} oldest messages")]
    private partial void LogDropped(int count);
}

/// <summary>Moves messages from the outbox to IoT Hub, oldest first.</summary>
public sealed partial class Sender(Outbox outbox, ICloud cloud, Poller poller, ILogger<Sender> log) : BackgroundService
{
    private static readonly TimeSpan LongestPause = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RetryAsync(() => cloud.ConnectAsync(poller.ChangeSetpointsAsync, stoppingToken), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            foreach (var message in outbox.Oldest(100))
            {
                // Removed only after the confirmation. A crash in between sends it twice, which the cloud side tolerates.
                await RetryAsync(() => cloud.SendAsync(message, stoppingToken), stoppingToken);
                outbox.Remove(message.Id);
            }
            if (outbox.Oldest(1).Count == 0) await outbox.WaitAsync(TimeSpan.FromSeconds(30), stoppingToken);
        }
    }

    private async Task RetryAsync(Func<Task> action, CancellationToken stop)
    {
        for (var pause = TimeSpan.FromSeconds(1); ; pause = pause * 2 < LongestPause ? pause * 2 : LongestPause)
        {
            try
            {
                await action();
                return;
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                LogRetry(e.Message, pause);
                await Task.Delay(pause * (0.5 + Random.Shared.NextDouble() / 2), stop);
            }
        }
    }

    [LoggerMessage(LogLevel.Warning, "The cloud is out of reach ({Reason}). Trying again within {Pause}")]
    private partial void LogRetry(string reason, TimeSpan pause);
}

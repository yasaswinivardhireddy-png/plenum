using Azure.Messaging.EventHubs;
using Azure.Messaging.EventHubs.Consumer;
using Azure.Messaging.EventHubs.Primitives;
using Azure.Messaging.EventHubs.Processor;
using Microsoft.Extensions.Options;
using Plenum.Contracts;
using Plenum.Data;

namespace Plenum.Ingest;

public sealed class IngestOptions
{
    public string EventHubName { get; set; } = "telemetry";
    public string ConsumerGroup { get; set; } = "$Default";
    public int BatchSize { get; set; } = 100;

    /// <summary>For the local stand-in of IoT Hub only: accept the sender as a normal message property.</summary>
    public bool TrustDeviceIdProperty { get; set; }
}

/// <summary>
/// Reads the event stream of IoT Hub. Several instances share the partitions among themselves, and each partition
/// continues at its last checkpoint, whoever takes it over.
/// </summary>
public sealed partial class EventReader(
    CheckpointStore checkpoints, string connectionString, IOptions<IngestOptions> options, MessageHandler handler, ILogger<EventReader> log)
    : PluggableCheckpointStoreEventProcessor<EventProcessorPartition>(checkpoints, options.Value.BatchSize, options.Value.ConsumerGroup,
        connectionString, options.Value.EventHubName, new EventProcessorOptions
        {
            DefaultStartingPosition = EventPosition.Earliest,
            LoadBalancingUpdateInterval = TimeSpan.FromSeconds(5),
            PartitionOwnershipExpirationInterval = TimeSpan.FromSeconds(20),
            MaximumWaitTime = TimeSpan.FromSeconds(1),
        })
{
    // Set by IoT Hub itself when the device has signed in. The device cannot choose it.
    private const string DeviceId = "iothub-connection-device-id";

    protected override async Task OnProcessingEventBatchAsync(
        IEnumerable<EventData> events, EventProcessorPartition partition, CancellationToken cancellationToken)
    {
        var batch = events.ToList();
        if (batch.Count == 0) return;
        var messages = batch.Select(message => new IncomingMessage(Sender(message), Property(message, MessageBody.TypeProperty), message.EventBody.ToMemory())).ToList();
        for (var pause = TimeSpan.FromMilliseconds(200); ; pause = TimeSpan.FromSeconds(Math.Min(pause.TotalSeconds * 2, 30)))
        {
            try
            {
                await handler.HandleAsync(messages, cancellationToken);
                await UpdateCheckpointAsync(partition.PartitionId, CheckpointPosition.FromEvent(batch[^1]), cancellationToken);
                return;
            }
            catch (Exception e) when (!cancellationToken.IsCancellationRequested)
            {
                // A database is out of reach. Skipping the batch would lose readings, so this partition waits.
                LogRetry(e, partition.PartitionId, pause);
                await Task.Delay(pause, cancellationToken);
            }
        }
    }

    protected override Task OnProcessingErrorAsync(
        Exception exception, EventProcessorPartition partition, string operationDescription, CancellationToken cancellationToken)
    {
        LogStreamError(exception, operationDescription);
        return Task.CompletedTask;
    }

    private string? Sender(EventData message) =>
        message.SystemProperties.TryGetValue(DeviceId, out var stamped) ? stamped.ToString()
        : options.Value.TrustDeviceIdProperty ? Property(message, DeviceId)
        : null;

    private static string? Property(EventData message, string name) =>
        message.Properties.TryGetValue(name, out var value) ? value as string : null;

    [LoggerMessage(LogLevel.Error, "Could not store a batch of partition {Partition}. Trying again in {Pause}")]
    private partial void LogRetry(Exception exception, string partition, TimeSpan pause);

    [LoggerMessage(LogLevel.Warning, "Event stream: {Operation} failed")]
    private partial void LogStreamError(Exception exception, string operation);
}

/// <summary>Prepares the stores and runs the event stream.</summary>
public sealed class IngestService(EventReader stream, TelemetryStore telemetry, StateStore states, Azure.Storage.Blobs.BlobContainerClient checkpoints) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await checkpoints.CreateIfNotExistsAsync(cancellationToken: stoppingToken);
        await telemetry.CreateAsync(stoppingToken);
        await states.CreateIndexesAsync(stoppingToken);
        await stream.StartProcessingAsync(stoppingToken);
        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            await stream.StopProcessingAsync(CancellationToken.None);  // Hands the partitions over to the other instances.
        }
    }
}

/// <summary>Raises an alarm for zones that have fallen silent.</summary>
public sealed partial class OfflineMonitor(
    StateStore states, AlarmStore alarms, IOptions<ComfortOptions> comfort, TimeProvider clock, ILogger<OfflineMonitor> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await CheckAsync(stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                LogFailed(e);
            }
        }
    }

    public async Task CheckAsync(CancellationToken stop)
    {
        var limit = comfort.Value.OfflineAfter;
        var now = clock.GetUtcNow();
        foreach (var tenant in (await states.SilentZonesAsync(now - limit, stop)).GroupBy(zone => zone.TenantId))
        {
            await alarms.ApplyAsync(tenant.Key, [.. tenant.Select(zone => (zone.ZoneId, new AlarmChange(ComfortRules.Offline, zone.At + limit,
                $"No reading since {zone.At:yyyy-MM-dd HH:mm:ss} UTC", "high")))], stop);
            await states.SaveZonesAsync([.. tenant.Select(zone => zone with { Offline = true, UpdatedAt = now })], stop);
        }
    }

    [LoggerMessage(LogLevel.Error, "Could not check for silent zones")]
    private partial void LogFailed(Exception exception);
}

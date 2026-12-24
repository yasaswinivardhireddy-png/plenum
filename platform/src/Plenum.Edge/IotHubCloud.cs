using System.Text;
using System.Text.Json;
using Microsoft.Azure.Devices.Client;
using Microsoft.Azure.Devices.Client.Transport.Mqtt;
using Microsoft.Extensions.Options;
using Plenum.Contracts;

namespace Plenum.Edge;

/// <summary>The gateway's connection to Azure IoT Hub: sends messages and receives commands.</summary>
public interface ICloud
{
    Task ConnectAsync(Func<SetpointCommand, CancellationToken, Task<SetpointResult>> onSetpoint, CancellationToken stop);

    /// <summary>Completes when IoT Hub has stored the message.</summary>
    Task SendAsync(OutboxMessage message, CancellationToken stop);
}

public sealed partial class IotHubCloud : ICloud, IAsyncDisposable
{
    private readonly ILogger<IotHubCloud> log;
    private readonly DeviceClient client;

    public IotHubCloud(IOptions<EdgeOptions> options, ILogger<IotHubCloud> log)
        : this(options.Value.HubConnectionString, new MqttTransportSettings(TransportType.Mqtt_Tcp_Only), log)
    {
    }

    internal IotHubCloud(string connectionString, ITransportSettings transport, ILogger<IotHubCloud> log)
    {
        this.log = log;
        client = DeviceClient.CreateFromConnectionString(connectionString, [transport]);
        // The SDK reconnects by itself, for as long as it takes.
        client.SetConnectionStatusChangesHandler((status, reason) => LogConnection(status, reason));
    }

    public async Task ConnectAsync(Func<SetpointCommand, CancellationToken, Task<SetpointResult>> onSetpoint, CancellationToken stop)
    {
        await client.OpenAsync(stop);
        await client.SetMethodHandlerAsync(SetpointCommand.Method, async (request, _) =>
        {
            try
            {
                var command = JsonSerializer.Deserialize(request.Data, MessageJson.Default.SetpointCommand)
                    ?? throw new JsonException("The command is empty.");
                if (SetpointCommand.Problem(command.CoolSetpoint, command.HeatSetpoint) is { } problem) return Answer(422, problem);
                var result = await onSetpoint(command, stop);
                return new MethodResponse(JsonSerializer.SerializeToUtf8Bytes(result, MessageJson.Default.SetpointResult), 200);
            }
            catch (JsonException e)
            {
                return Answer(400, e.Message);
            }
            catch (CommandRefusedException e)
            {
                return Answer(502, e.Message);
            }
        }, null, stop);
    }

    public async Task SendAsync(OutboxMessage message, CancellationToken stop)
    {
        using var send = new Message(message.Body) { ContentType = "application/json", ContentEncoding = "gzip" };
        send.Properties[MessageBody.TypeProperty] = message.Type;
        await client.SendEventAsync(send, stop);
    }

    public async ValueTask DisposeAsync()
    {
        await client.CloseAsync();
        client.Dispose();
    }

    private static MethodResponse Answer(int status, string error) =>
        new(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new CommandError(error), MessageJson.Default.CommandError)), status);

    [LoggerMessage(LogLevel.Information, "IoT Hub connection: {Status} ({Reason})")]
    private partial void LogConnection(ConnectionStatus status, ConnectionStatusChangeReason reason);
}

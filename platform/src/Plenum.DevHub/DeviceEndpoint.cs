using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using MQTTnet;
using MQTTnet.Protocol;
using MQTTnet.Server;

namespace Plenum.DevHub;

public sealed record DeviceMessage(string DeviceId, IReadOnlyDictionary<string, string> Properties, byte[] Body);

public sealed record MethodResult(int Status, byte[] Payload);

/// <summary>
/// The device side of IoT Hub, as far as the gateway uses it: MQTT over TLS, telemetry and direct methods.
/// Topics and credentials follow the public description of the protocol, so the official device SDK works unchanged.
/// </summary>
public sealed class DeviceEndpoint : IAsyncDisposable
{
    private const string MethodRequests = "$iothub/methods/POST/", MethodResponses = "$iothub/methods/res/";

    private readonly string hostName;
    private readonly IReadOnlyDictionary<string, string> deviceKeys;
    private readonly Func<DeviceMessage, CancellationToken, Task> onMessage;
    private readonly MqttServer server;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<MethodResult>> waiting = new();
    private long lastRequest;

    public DeviceEndpoint(string hostName, int port, X509Certificate2 certificate, IReadOnlyDictionary<string, string> deviceKeys,
        Func<DeviceMessage, CancellationToken, Task> onMessage)
    {
        this.hostName = hostName;
        this.deviceKeys = deviceKeys;
        this.onMessage = onMessage;
        var factory = new MqttServerFactory();
        server = factory.CreateMqttServer(factory.CreateServerOptionsBuilder()
            .WithoutDefaultEndpoint()
            .WithEncryptedEndpoint().WithEncryptedEndpointPort(port).WithEncryptionCertificate(certificate)
            .Build());
        server.ValidatingConnectionAsync += Authenticate;
        server.InterceptingPublishAsync += ReceiveAsync;
    }

    public Task StartAsync() => server.StartAsync();

    /// <summary>Calls a direct method on a device. Returns null when the device is not connected or does not answer in time.</summary>
    public async Task<MethodResult?> InvokeAsync(string deviceId, string method, byte[] payload, TimeSpan timeout, CancellationToken stop)
    {
        var session = (await server.GetSessionsAsync()).FirstOrDefault(session => session.Id == deviceId);
        var connected = (await server.GetClientsAsync()).Any(client => client.Id == deviceId);
        if (session is null || !connected) return null;

        var request = Interlocked.Increment(ref lastRequest).ToString("x", CultureInfo.InvariantCulture);
        var response = waiting[request] = new TaskCompletionSource<MethodResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            // Goes to this session only: every device listens to the same topic.
            session.TryEnqueueApplicationMessage(new MqttApplicationMessageBuilder()
                .WithTopic($"{MethodRequests}{method}/?$rid={request}").WithPayload(payload).Build(), out _);
            return await response.Task.WaitAsync(timeout, stop);
        }
        catch (TimeoutException)
        {
            return null;
        }
        finally
        {
            waiting.TryRemove(request, out _);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await server.StopAsync(new MqttServerStopOptions());
        server.Dispose();
    }

    private Task Authenticate(ValidatingConnectionEventArgs connection)
    {
        var accepted = deviceKeys.TryGetValue(connection.ClientId, out var key)
            && connection.UserName.StartsWith($"{hostName}/{connection.ClientId}/", StringComparison.OrdinalIgnoreCase)
            && SharedAccessSignature.IsValid(connection.Password, $"{hostName}/devices/{connection.ClientId}", key, DateTimeOffset.UtcNow);
        connection.ReasonCode = accepted ? MqttConnectReasonCode.Success : MqttConnectReasonCode.NotAuthorized;
        return Task.CompletedTask;
    }

    private async Task ReceiveAsync(InterceptingPublishEventArgs publish)
    {
        publish.ProcessPublish = false;  // Nothing goes from device to device.
        var topic = publish.ApplicationMessage.Topic;
        var telemetry = $"devices/{publish.ClientId}/messages/events/";
        if (topic.StartsWith(telemetry, StringComparison.Ordinal))
        {
            var message = new DeviceMessage(publish.ClientId, Parse(topic[telemetry.Length..]), publish.ApplicationMessage.Payload.ToArray());
            try
            {
                await onMessage(message, publish.CancellationToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                publish.CloseConnection = true;  // No confirmation, so the device sends the message again.
                throw;
            }
        }
        else if (topic.StartsWith(MethodResponses, StringComparison.Ordinal))
        {
            // $iothub/methods/res/{status}/?$rid={request}
            var parts = topic[MethodResponses.Length..].Split('/', 2);
            var request = parts.Length == 2 && Parse(parts[1]).TryGetValue("$rid", out var id) ? id : "";
            if (int.TryParse(parts[0], CultureInfo.InvariantCulture, out var status) && waiting.TryGetValue(request, out var response))
                response.TrySetResult(new MethodResult(status, publish.ApplicationMessage.Payload.ToArray()));
        }
        else
        {
            publish.CloseConnection = true;  // IoT Hub, too, ends the connection of a device that uses other topics.
        }
    }

    // The property list may start with '?' and end with '/'.
    private static Dictionary<string, string> Parse(string properties) => properties.TrimStart('?').TrimEnd('/')
        .Split('&', StringSplitOptions.RemoveEmptyEntries)
        .Select(pair => pair.Split('=', 2))
        .ToDictionary(pair => WebUtility.UrlDecode(pair[0]), pair => pair.Length == 2 ? WebUtility.UrlDecode(pair[1]) : "");
}

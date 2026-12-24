extern alias DevHub;
extern alias Edge;

using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DevHub::Plenum.DevHub;
using Edge::Plenum.Edge;
using Microsoft.Azure.Devices.Client;
using Microsoft.Azure.Devices.Client.Transport.Mqtt;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Plenum.Contracts;

namespace Plenum.UnitTests;

public sealed class MessageBodyTests
{
    [Fact]
    public void Packs_readings_into_a_tenth_of_their_size()
    {
        var message = new Telemetry([.. Enumerable.Range(0, 100).Select(i => ComfortRulesTests.At(i, 20 + i * 0.07))]);
        var json = JsonSerializer.SerializeToUtf8Bytes(message, MessageJson.Default.Telemetry);
        var packed = MessageBody.Pack(message, MessageJson.Default.Telemetry);

        Assert.True(packed.Length < json.Length / 8, $"{json.Length} -> {packed.Length}");
        Assert.Equal(message.Readings, MessageBody.Unpack(packed, MessageJson.Default.Telemetry).Readings);
    }

    [Fact]
    public void Refuses_a_small_message_that_unpacks_to_a_huge_one()
    {
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.Optimal)) gzip.Write(new byte[50_000_000]);
        Assert.Throws<InvalidDataException>(() => MessageBody.Unpack(buffer.ToArray(), MessageJson.Default.Telemetry));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("""{"readings": 5}""")]
    public void Refuses_what_is_not_a_message(string text)
    {
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.Optimal)) gzip.Write(Encoding.UTF8.GetBytes(text));
        Assert.Throws<InvalidDataException>(() => MessageBody.Unpack(buffer.ToArray(), MessageJson.Default.Telemetry));
        Assert.Throws<InvalidDataException>(() => MessageBody.Unpack(Encoding.UTF8.GetBytes(text), MessageJson.Default.Telemetry));
    }
}

public sealed class OutboxTests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), $"outbox-{Guid.NewGuid():N}.db");

    [Fact]
    public void Keeps_messages_in_order_over_a_restart()
    {
        using (var outbox = Open())
            for (byte i = 0; i < 5; i++) outbox.Add("telemetry", [i]);
        using (var outbox = Open())
        {
            Assert.Equal([0, 1, 2], outbox.Oldest(3).Select(message => message.Body[0]));
            outbox.Remove(outbox.Oldest(1)[0].Id);
        }
        using (var outbox = Open()) Assert.Equal([1, 2, 3, 4], outbox.Oldest(10).Select(message => message.Body[0]));
    }

    [Fact]
    public void Drops_the_oldest_messages_when_it_is_full()
    {
        using var outbox = Open(limit: 3);
        Assert.Equal([0, 0, 0, 1, 1], Enumerable.Range(0, 5).Select(i => outbox.Add("telemetry", [(byte)i])));
        Assert.Equal([2, 3, 4], outbox.Oldest(10).Select(message => message.Body[0]));
    }

    public void Dispose()
    {
        foreach (var file in Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + "*")) File.Delete(file);
    }

    private Outbox Open(int limit = 100) => new(Options.Create(new EdgeOptions { OutboxPath = path, OutboxLimit = limit }));
}

/// <summary>The gateway's cloud side, with the official Azure IoT device SDK, against the local stand-in for IoT Hub.</summary>
public sealed class IotHubTests : IAsyncLifetime
{
    private const string Host = "127.0.0.1", Gateway = "gw-test";
    private static readonly string Key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    private readonly ConcurrentQueue<DeviceMessage> received = new();
    private readonly X509Certificate2 certificate = SelfSigned();
    private Func<DeviceMessage, Task> onMessage;
    private DeviceEndpoint hub;

    public IotHubTests()
    {
        onMessage = message =>
        {
            received.Enqueue(message);
            return Task.CompletedTask;
        };
        hub = Hub();
    }

    public async ValueTask InitializeAsync() => await hub.StartAsync();
    public async ValueTask DisposeAsync() => await hub.DisposeAsync();

    [Fact]
    public async Task Delivers_messages_with_the_identity_of_the_signed_in_device()
    {
        await using var cloud = Cloud(Key);
        await cloud.ConnectAsync((_, _) => throw new NotSupportedException(), Stop);
        await cloud.SendAsync(new OutboxMessage(1, MessageBody.TelemetryType, [1, 2, 3]), Stop);

        var message = Assert.Single(received);
        Assert.Equal((Gateway, "telemetry"), (message.DeviceId, message.Properties["type"]));
        Assert.Equal(new byte[] { 1, 2, 3 }, message.Body);
    }

    [Fact]
    public async Task Refuses_a_device_with_the_wrong_key()
    {
        using var client = Client(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        client.SetRetryPolicy(new NoRetry());
        await Assert.ThrowsAnyAsync<Exception>(() => client.OpenAsync(Stop));
        Assert.Empty(received);
    }

    [Fact]
    public async Task Carries_commands_to_the_gateway_and_the_answer_back()
    {
        await using var cloud = Cloud(Key);
        await cloud.ConnectAsync((command, _) => command.Controller == 7
            ? throw new CommandRefusedException("Controller 7 does not answer.")
            : Task.FromResult(new SetpointResult(command.CoolSetpoint, command.HeatSetpoint)), Stop);

        Assert.Equal((200, """{"coolSetpoint":25,"heatSetpoint":21}"""), await InvokeAsync(new SetpointCommand(1, 25, 21)));
        Assert.Equal((502, """{"error":"Controller 7 does not answer."}"""), await InvokeAsync(new SetpointCommand(7, 25, 21)));
        Assert.Equal(422, (await InvokeAsync(new SetpointCommand(1, 25, 24.5))).Status);
        Assert.Equal(422, (await InvokeAsync(new SetpointCommand(1, 60, 21))).Status);
        Assert.Null(await hub.InvokeAsync("gw-unknown", "setpoint", [], TimeSpan.FromSeconds(1), Stop));
    }

    [Fact]
    public async Task Loses_no_message_while_the_hub_is_out_of_reach()
    {
        var path = Path.Combine(Path.GetTempPath(), $"outbox-{Guid.NewGuid():N}.db");
        var options = Options.Create(new EdgeOptions { OutboxPath = path, PollSeconds = 1 });
        using var outbox = new Outbox(options);
        await using var cloud = Cloud(Key);
        using var poller = new Poller(new SilentNetwork(), outbox, options, NullLogger<Poller>.Instance);
        using var sender = new Sender(outbox, cloud, poller, NullLogger<Sender>.Instance);
        await sender.StartAsync(Stop);

        for (byte i = 0; i < 60; i++)
        {
            outbox.Add("telemetry", [i]);
            if (i == 20) await hub.DisposeAsync();
            if (i == 40)
            {
                hub = Hub();
                await hub.StartAsync();
            }
            await Task.Delay(50, Stop);
        }

        await Until(() => outbox.Oldest(1).Count == 0, TimeSpan.FromSeconds(60));
        await sender.StopAsync(Stop);
        // A message may arrive twice when the connection breaks before its confirmation, but none may be missing.
        Assert.Equal(Enumerable.Range(0, 60), received.Select(message => (int)message.Body[0]).Distinct().Order());
    }

    [Fact]
    public void Checks_every_part_of_a_signature()
    {
        var now = DateTimeOffset.UtcNow;
        string Token(string resource, DateTimeOffset expiry, string key)
        {
            var (sr, se) = (WebUtility.UrlEncode(resource), expiry.ToUnixTimeSeconds());
            var signature = Convert.ToBase64String(HMACSHA256.HashData(Convert.FromBase64String(key), Encoding.UTF8.GetBytes($"{sr}\n{se}")));
            return $"SharedAccessSignature sr={sr}&sig={WebUtility.UrlEncode(signature)}&se={se}";
        }

        var good = Token("hub/devices/a", now.AddMinutes(5), Key);
        Assert.True(SharedAccessSignature.IsValid(good, "hub/devices/a", Key, now));
        Assert.False(SharedAccessSignature.IsValid(good, "hub/devices/b", Key, now));
        Assert.False(SharedAccessSignature.IsValid(good, "hub/devices/a", Key, now.AddMinutes(6)));
        Assert.False(SharedAccessSignature.IsValid(good.Replace("se=1", "se=2", StringComparison.Ordinal), "hub/devices/a", Key, now));
        Assert.False(SharedAccessSignature.IsValid(Token("hub/devices/a", now.AddMinutes(5), Convert.ToBase64String(new byte[32])), "hub/devices/a", Key, now));
        Assert.False(SharedAccessSignature.IsValid("SharedAccessSignature nonsense", "hub/devices/a", Key, now));
        Assert.False(SharedAccessSignature.IsValid(null, "hub/devices/a", Key, now));
    }

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private static async Task Until(Func<bool> condition, TimeSpan timeout)
    {
        for (var end = DateTime.UtcNow + timeout; !condition(); await Task.Delay(50, Stop))
            Assert.True(DateTime.UtcNow < end, "Timed out.");
    }

    private async Task<(int Status, string Payload)> InvokeAsync(SetpointCommand command)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(command, MessageJson.Default.SetpointCommand);
        var result = await hub.InvokeAsync(Gateway, SetpointCommand.Method, payload, TimeSpan.FromSeconds(10), Stop);
        Assert.NotNull(result);
        return (result.Status, Encoding.UTF8.GetString(result.Payload));
    }

    private DeviceEndpoint Hub() => new(Host, 8883, certificate, new Dictionary<string, string> { [Gateway] = Key }, (message, _) => onMessage(message));

    private static string ConnectionString(string key) => $"HostName={Host};DeviceId={Gateway};SharedAccessKey={key}";

    private MqttTransportSettings Transport() => new(TransportType.Mqtt_Tcp_Only)
    {
        RemoteCertificateValidationCallback = (_, presented, _, _) => presented!.GetCertHashString() == certificate.GetCertHashString(),
    };

    private IotHubCloud Cloud(string key) => new(ConnectionString(key), Transport(), NullLogger<IotHubCloud>.Instance);
    private DeviceClient Client(string key) => DeviceClient.CreateFromConnectionString(ConnectionString(key), [Transport()]);

    private static X509Certificate2 SelfSigned()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={Host}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), null);  // Windows needs the key in this form.
    }

    private sealed class SilentNetwork : IBuildingNetwork
    {
        public IReadOnlyCollection<uint> Controllers => [];
        public Task<Inventory> DiscoverAsync(CancellationToken stop) => Task.FromResult(new Inventory([]));
        public Task<Reading?> ReadAsync(uint controller, CancellationToken stop) => Task.FromResult<Reading?>(null);
        public Task<SetpointResult> WriteSetpointsAsync(SetpointCommand command, CancellationToken stop) => throw new NotSupportedException();
    }
}

// A stand-in for Azure IoT Hub on a developer's machine and in CI. Microsoft offers emulators for Event Hubs and
// Storage, but none for IoT Hub. This one covers what Plenum uses: device sign-in, telemetry and direct methods.
// It is a test tool: it keeps no state and is never deployed.

using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Azure.Messaging.EventHubs;
using Azure.Messaging.EventHubs.Producer;
using Plenum.DevHub;

var builder = WebApplication.CreateBuilder(args);
var settings = builder.Configuration.GetSection("DevHub");
var hostName = settings["HostName"] ?? throw new InvalidOperationException("DevHub:HostName is missing.");
var serviceKey = settings["ServiceKey"] ?? throw new InvalidOperationException("DevHub:ServiceKey is missing.");
var devices = settings.GetSection("Devices").Get<Dictionary<string, string>>() ?? [];
var certificate = X509CertificateLoader.LoadPkcs12FromFile(settings["Certificate"]!, settings["CertificatePassword"]);
builder.WebHost.ConfigureKestrel(kestrel => kestrel.ListenAnyIP(443, endpoint => endpoint.UseHttps(certificate)));

await using var eventHub = new EventHubProducerClient(settings["EventHub"], settings["EventHubName"]);
await using var endpoint = new DeviceEndpoint(hostName, 8883, certificate, devices, async (message, stop) =>
{
    var data = new EventData(message.Body);
    foreach (var (name, value) in message.Properties.Where(property => !property.Key.StartsWith('$')))
        data.Properties[name] = value;
    // The real IoT Hub stamps the sender as a system property. The Event Hubs emulator does not let anyone set those,
    // so it travels as a normal property. Ingest accepts that only when it is told to (Ingest:TrustDeviceIdProperty).
    data.Properties["iothub-connection-device-id"] = message.DeviceId;
    await eventHub.SendAsync([data], new SendEventOptions { PartitionKey = message.DeviceId }, stop);
});
await endpoint.StartAsync();

var app = builder.Build();
app.MapGet("/healthz", () => "ok");
app.MapPost("/twins/{deviceId}/methods", async (string deviceId, HttpRequest request, CancellationToken stop) =>
{
    if (!SharedAccessSignature.IsValid(request.Headers.Authorization, hostName, serviceKey, DateTimeOffset.UtcNow))
        return Results.Unauthorized();
    var call = await request.ReadFromJsonAsync<JsonElement>(stop);
    var seconds = call.TryGetProperty("responseTimeoutInSeconds", out var timeout) ? timeout.GetInt32() : 30;
    var result = await endpoint.InvokeAsync(deviceId, call.GetProperty("methodName").GetString()!,
        JsonSerializer.SerializeToUtf8Bytes(call.GetProperty("payload")), TimeSpan.FromSeconds(seconds), stop);
    return result is null
        ? Results.Json(new { Message = "ErrorCode:DeviceNotOnline;The device is not connected or did not answer." }, statusCode: 404)
        : Results.Json(new { status = result.Status, payload = JsonSerializer.Deserialize<JsonElement>(result.Payload) });
});
await app.RunAsync();

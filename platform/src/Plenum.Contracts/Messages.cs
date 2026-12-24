using System.Buffers;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Plenum.Contracts;

/// <summary>What one room controller measured. Temperatures in °C, airflow in L/s, damper and reheat in percent.</summary>
public sealed record Reading(
    uint Controller,
    DateTimeOffset At,
    double ZoneTemp,
    double DischargeTemp,
    double SupplyTemp,
    double Airflow,
    double Damper,
    double Reheat,
    double CoolSetpoint,
    double HeatSetpoint,
    bool Occupied);

/// <summary>One polling round of a gateway.</summary>
public sealed record Telemetry(IReadOnlyList<Reading> Readings);

public sealed record ControllerInfo(uint Instance, string Name, string Vendor, string Model, string Firmware, string Address);

/// <summary>Every controller that a gateway has found on its building network.</summary>
public sealed record Inventory(IReadOnlyList<ControllerInfo> Controllers);

/// <summary>Command to a gateway: change both setpoints of one controller.</summary>
public sealed record SetpointCommand(uint Controller, double CoolSetpoint, double HeatSetpoint)
{
    public const string Method = "setpoint";
    public const double Lowest = 16, Highest = 30, SmallestGap = 1;

    /// <summary>Says what is wrong with the setpoints, or null. The API and the gateway both check them.</summary>
    public static string? Problem(double cool, double heat) =>
        !double.IsFinite(cool) || !double.IsFinite(heat) || heat < Lowest || cool > Highest
            ? $"Setpoints must be between {Lowest} and {Highest} °C."
            : cool - heat < SmallestGap
                ? $"The cooling setpoint must be at least {SmallestGap} °C above the heating setpoint."
                : null;
}

/// <summary>What the controller reports after the change.</summary>
public sealed record SetpointResult(double CoolSetpoint, double HeatSetpoint);

public sealed record CommandError(string Error);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Telemetry))]
[JsonSerializable(typeof(Inventory))]
[JsonSerializable(typeof(SetpointCommand))]
[JsonSerializable(typeof(SetpointResult))]
[JsonSerializable(typeof(CommandError))]
public sealed partial class MessageJson : JsonSerializerContext;

/// <summary>
/// Message bodies are gzipped JSON. IoT Hub charges per 4 KB, and readings shrink to about a tenth of their size.
/// </summary>
public static class MessageBody
{
    public const string TypeProperty = "type", TelemetryType = "telemetry", InventoryType = "inventory";
    private const int LargestBody = 4 * 1024 * 1024;

    public static byte[] Pack<T>(T message, JsonTypeInfo<T> type)
    {
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.Fastest))
            JsonSerializer.Serialize(gzip, message, type);
        return buffer.ToArray();
    }

    /// <exception cref="InvalidDataException">The body is not a message of this type, or unpacks to more than 4 MB.</exception>
    public static T Unpack<T>(ReadOnlyMemory<byte> body, JsonTypeInfo<T> type)
    {
        var json = ArrayPool<byte>.Shared.Rent(LargestBody + 1);
        try
        {
            using var gzip = new GZipStream(new MemoryStream(body.ToArray()), CompressionMode.Decompress);
            var length = gzip.ReadAtLeast(json, LargestBody + 1, throwOnEndOfStream: false);
            if (length > LargestBody) throw new InvalidDataException("The message is too large.");
            return JsonSerializer.Deserialize(json.AsSpan(0, length), type) ?? throw new InvalidDataException("The message is empty.");
        }
        catch (JsonException e)
        {
            throw new InvalidDataException("The message is not valid JSON of the expected shape.", e);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(json);
        }
    }
}

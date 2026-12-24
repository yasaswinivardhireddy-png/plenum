using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Plenum.Contracts;
using Plenum.Data;

namespace Plenum.Ingest;

public sealed class ComfortOptions
{
    /// <summary>Degrees outside the setpoints that count as uncomfortable.</summary>
    [Range(0.1, 10)]
    public double Tolerance { get; set; } = 1;

    /// <summary>How long a zone may be uncomfortable before an alarm is raised.</summary>
    public TimeSpan Patience { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>How long a zone may be silent before it counts as offline.</summary>
    public TimeSpan OfflineAfter { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>An alarm to raise, or to clear when there is no detail.</summary>
public sealed record AlarmChange(string Kind, DateTimeOffset At, string? Detail = null, string Severity = "medium");

/// <summary>
/// Decides when a zone is in alarm. Works with the time of the readings, not of the clock, so a reading that arrives late
/// or twice gives the same result.
/// </summary>
public static class ComfortRules
{
    public const string TooWarm = "too-warm", TooCold = "too-cold", Offline = "offline";
    private const double SevereDegrees = 3;

    public static (ZoneState State, IReadOnlyList<AlarmChange> Changes) Apply(
        ZoneState? previous, string tenantId, int zoneId, Reading reading, ComfortOptions options, DateTimeOffset now)
    {
        var changes = new List<AlarmChange>();
        // While a gateway catches up after an outage its readings are old, and the zone is still out of reach.
        var offline = previous?.Offline == true && now - reading.At > options.OfflineAfter;
        if (previous?.Offline == true && !offline) changes.Add(new AlarmChange(Offline, reading.At));

        var state = new ZoneState
        {
            Id = ZoneState.Key(tenantId, zoneId),
            TenantId = tenantId,
            ZoneId = zoneId,
            At = reading.At,
            Latest = reading,
            WarmSince = Follow(TooWarm, previous?.WarmSince, reading.ZoneTemp - reading.CoolSetpoint,
                $"above the cooling setpoint of {reading.CoolSetpoint:0.0}"),
            ColdSince = Follow(TooCold, previous?.ColdSince, reading.HeatSetpoint - reading.ZoneTemp,
                $"below the heating setpoint of {reading.HeatSetpoint:0.0}"),
            Offline = offline,
            UpdatedAt = now,
        };
        return (state, changes);

        // Returns since when the zone has been outside its range, or null.
        DateTimeOffset? Follow(string kind, DateTimeOffset? since, double degreesOutside, FormattableString where)
        {
            var inAlarm = since is not null && previous!.At - since >= options.Patience;
            // An alarm ends only when the zone is well inside its range again. Otherwise it would come and go.
            // An empty room may drift: nobody is there to notice.
            var outside = reading.Occupied && degreesOutside > (inAlarm ? options.Tolerance / 2 : options.Tolerance);
            if (!outside)
            {
                if (inAlarm) changes.Add(new AlarmChange(kind, reading.At));
                return null;
            }

            since ??= reading.At;
            if (!inAlarm && reading.At - since >= options.Patience)
            {
                var detail = string.Create(CultureInfo.InvariantCulture,
                    $"{reading.ZoneTemp:0.0} °C, {degreesOutside:0.0} °C {FormattableString.Invariant(where)} °C");
                changes.Add(new AlarmChange(kind, since.Value + options.Patience, detail, degreesOutside >= SevereDegrees ? "high" : "medium"));
            }
            return since;
        }
    }
}

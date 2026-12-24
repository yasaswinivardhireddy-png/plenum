extern alias Ingest;

using Ingest::Plenum.Ingest;
using Plenum.Contracts;
using Plenum.Data;

namespace Plenum.UnitTests;

public class ComfortRulesTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly ComfortOptions Options = new() { Tolerance = 1, Patience = TimeSpan.FromMinutes(10), OfflineAfter = TimeSpan.FromMinutes(1) };

    public static Reading At(double minutes, double temperature, bool occupied = true) =>
        new(1001, Start.AddMinutes(minutes), temperature, 13, 13, 200, 60, 0, 24, 21, occupied);

    // Applies readings in order, as if each arrived right after it was taken.
    private static (ZoneState? State, List<AlarmChange> Changes) Run(ZoneState? state, params Reading[] readings)
    {
        var all = new List<AlarmChange>();
        foreach (var reading in readings)
        {
            (state, var changes) = ComfortRules.Apply(state, "a", 1, reading, Options, reading.At);
            all.AddRange(changes);
        }
        return (state, all);
    }

    [Fact]
    public void Raises_one_alarm_when_a_zone_stays_too_warm()
    {
        var (_, changes) = Run(null, [.. Enumerable.Range(0, 60).Select(minute => At(minute, 26.5))]);

        var alarm = Assert.Single(changes);
        Assert.Equal((ComfortRules.TooWarm, Start.AddMinutes(10), "medium"), (alarm.Kind, alarm.At, alarm.Severity));
        Assert.Equal("26.5 °C, 2.5 °C above the cooling setpoint of 24.0 °C", alarm.Detail);
    }

    [Fact]
    public void Ignores_a_short_peak() =>
        Assert.Empty(Run(null, At(0, 24), At(1, 26), At(8, 26), At(9, 24.2), At(12, 26), At(20, 26)).Changes);

    [Fact]
    public void Ends_an_alarm_only_when_the_zone_is_well_inside_its_range_again()
    {
        var (state, _) = Run(null, At(0, 26), At(10, 26));
        var (stillWarm, none) = Run(state, At(11, 24.9), At(12, 25.1), At(13, 24.8));
        Assert.Empty(none);
        var cleared = Assert.Single(Run(stillWarm, At(14, 24.3)).Changes);
        Assert.Equal((ComfortRules.TooWarm, (string?)null), (cleared.Kind, cleared.Detail));
    }

    [Fact]
    public void Rates_large_differences_as_high() =>
        Assert.Equal("high", Assert.Single(Run(null, At(0, 17), At(10, 17)).Changes) switch
        {
            { Kind: ComfortRules.TooCold } alarm => alarm.Severity,
            var other => other.Kind,
        });

    [Fact]
    public void Leaves_empty_rooms_alone() => Assert.Empty(Run(null, At(0, 28, occupied: false), At(30, 29, occupied: false)).Changes);

    [Fact]
    public void Keeps_a_zone_offline_while_the_gateway_sends_old_readings()
    {
        var offline = Run(null, At(0, 23)).State! with { Offline = true };
        var now = Start.AddHours(2);

        var (catchingUp, none) = ComfortRules.Apply(offline, "a", 1, At(1, 23), Options, now);
        Assert.Empty(none);
        Assert.True(catchingUp.Offline);

        var (online, changes) = ComfortRules.Apply(catchingUp, "a", 1, At(120, 23), Options, now);
        Assert.Equal(ComfortRules.Offline, Assert.Single(changes).Kind);
        Assert.False(online.Offline);
    }

    // A crash can cut the stream anywhere. Replaying from any earlier state must raise the same alarms at the same times.
    [Fact]
    public void Gives_the_same_alarms_when_readings_are_repeated_from_any_point()
    {
        var random = new Random(7);
        var readings = Enumerable.Range(0, 300).Select(minute => At(minute, 24 + 2.5 * Math.Sin(minute / 25.0) + random.NextDouble() / 2)).ToArray();
        var expected = Run(null, readings).Changes;
        Assert.True(expected.Count >= 4);

        for (var cut = 1; cut < readings.Length; cut += 7)
        {
            var (saved, before) = Run(null, readings[..cut]);
            var (_, after) = Run(saved, readings[cut..]);
            Assert.Equal(expected, [.. before, .. after]);
        }
    }
}

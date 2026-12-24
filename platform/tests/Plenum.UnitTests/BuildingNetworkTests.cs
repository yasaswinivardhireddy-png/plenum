extern alias Edge;

using System.Diagnostics;
using Edge::Plenum.Edge;
using Microsoft.Extensions.Options;
using Plenum.Contracts;

namespace Plenum.UnitTests;

/// <summary>The gateway and the real controller firmware, talking BACnet/IP to each other.</summary>
public sealed class BuildingNetworkTests : IDisposable
{
    private const string Path = "PLENUM_CONTROLLER";
    private readonly List<Process> controllers = [];

    [Fact]
    public async Task Finds_reads_and_changes_real_controllers()
    {
        var program = Environment.GetEnvironmentVariable(Path);
        Assert.SkipWhen(program is null, $"Set {Path} to the controller program built from /firmware.");
        var stop = TestContext.Current.CancellationToken;
        foreach (var (instance, port) in new[] { (1001, 47811), (1002, 47812) }) Start(program, instance, port);

        var options = new EdgeOptions { LocalAddress = "127.0.0.1", Targets = { "127.0.0.1:47811", "127.0.0.1:47812" } };
        using var network = new BacnetNetwork(Options.Create(options), TimeProvider.System);
        var found = await network.DiscoverAsync(stop);
        for (var i = 0; i < 10 && found.Controllers.Count < 2; i++) found = await network.DiscoverAsync(stop);
        Assert.Equal([(1001u, "VAV-1001", "PL-VAV1"), (1002u, "VAV-1002", "PL-VAV1")], found.Controllers.Select(info => (info.Instance, info.Name, info.Model)));

        var reading = await network.ReadAsync(1001, stop);
        Assert.NotNull(reading);
        Assert.InRange(reading.ZoneTemp, 15, 35);
        Assert.Equal((24, 21, true), (reading.CoolSetpoint, reading.HeatSetpoint, reading.Occupied));

        // Up and down: at no moment may heating and cooling overlap.
        foreach (var (cool, heat) in new[] { (28.0, 26.0), (19.0, 17.0), (23.5, 20.5) })
            Assert.Equal(new SetpointResult(cool, heat), await network.WriteSetpointsAsync(new SetpointCommand(1001, cool, heat), stop));
        Assert.Equal(24, (await network.ReadAsync(1002, stop))!.CoolSetpoint);

        var unknown = await Assert.ThrowsAsync<CommandRefusedException>(() => network.WriteSetpointsAsync(new SetpointCommand(9, 24, 21), stop));
        Assert.Contains("not on this building network", unknown.Message, StringComparison.Ordinal);
        controllers[1].Kill();
        Assert.Null(await network.ReadAsync(1002, stop));
    }

    public void Dispose()
    {
        foreach (var controller in controllers)
        {
            if (!controller.HasExited) controller.Kill();
            controller.Dispose();
        }
    }

    private void Start(string program, int instance, int port)
    {
        var start = new ProcessStartInfo(program) { UseShellExecute = false };
        start.Environment["PLENUM_DEVICE_ID"] = $"{instance}";
        start.Environment["PLENUM_PORT"] = $"{port}";
        controllers.Add(Process.Start(start)!);
    }
}

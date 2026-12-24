using System.ComponentModel.DataAnnotations;

namespace Plenum.Edge;

public sealed class EdgeOptions
{
    /// <summary>Connection string of this gateway's device identity in IoT Hub.</summary>
    [Required]
    public string HubConnectionString { get; set; } = "";

    /// <summary>Address of the network card on the building side. The cloud side is a different network.</summary>
    [Required]
    public string LocalAddress { get; set; } = "";

    /// <summary>Controllers that a broadcast does not reach, as "address:port".</summary>
    public IList<string> Targets { get; } = [];

    [Range(1, 3600)]
    public int PollSeconds { get; set; } = 5;

    [Range(5, 86400)]
    public int DiscoverySeconds { get; set; } = 60;

    /// <summary>File that keeps messages while the cloud is out of reach.</summary>
    [Required]
    public string OutboxPath { get; set; } = "outbox.db";

    /// <summary>Messages to keep: a day of readings at the default polling interval. The oldest go first.</summary>
    [Range(1, 10_000_000)]
    public int OutboxLimit { get; set; } = 17_280;
}

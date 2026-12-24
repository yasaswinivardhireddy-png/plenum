using System;
using System.Xml.Serialization;

namespace Plenum.WorkOrders;

/// <summary>One work order, in the shape and order of the SOAP contract. XmlIgnore marks what only the pages use.</summary>
public class WorkOrder
{
    public int Number { get; set; }
    public string ExternalId { get; set; }
    public string Site { get; set; }
    public string Location { get; set; }
    public string Title { get; set; }
    public string Description { get; set; }
    public int Priority { get; set; }
    public string Status { get; set; }
    public string AssignedTo { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string Resolution { get; set; }

    [XmlIgnore] public DateTime UpdatedAt { get; set; }
    [XmlIgnore] public byte[] Version { get; set; }
    [XmlIgnore] public string PriorityName => Priority switch { 1 => "High", 2 => "Medium", _ => "Low" };
    [XmlIgnore] public string StatusClass => Status switch { "Open" => "warm", "Assigned" => "cold", _ => "ok" };
}

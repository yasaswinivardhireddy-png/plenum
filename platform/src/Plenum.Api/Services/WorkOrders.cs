using System.ServiceModel;
using System.Xml.Serialization;
using Plenum.Data;

namespace Plenum.Api.Services;

public sealed record NewWorkOrder(string ExternalId, string Site, string Location, string Title, string Description, int Priority);

/// <summary>The work-order system that the maintenance teams already use.</summary>
public interface IWorkOrders
{
    /// <summary>Returns the number of the new work order, or of the existing one with the same external id.</summary>
    Task<int> CreateAsync(NewWorkOrder order, CancellationToken stop);

    Task<IReadOnlyList<WorkOrderView>> HistoryAsync(string site, string location, int max, CancellationToken stop);
}

/// <summary>For installations without that system.</summary>
public sealed class NoWorkOrders : IWorkOrders
{
    public Task<int> CreateAsync(NewWorkOrder order, CancellationToken stop) =>
        throw new ProblemException(StatusCodes.Status503ServiceUnavailable, "No work-order system is connected.");

    public Task<IReadOnlyList<WorkOrderView>> HistoryAsync(string site, string location, int max, CancellationToken stop) =>
        Task.FromResult<IReadOnlyList<WorkOrderView>>([]);
}

/// <summary>Calls the SOAP web service of the legacy ASP.NET Web Forms application.</summary>
public sealed partial class SoapWorkOrders(ChannelFactory<IWorkOrdersSoap> channels, string serviceKey, ITenant tenant, ILogger<SoapWorkOrders> log) : IWorkOrders
{
    public static ChannelFactory<IWorkOrdersSoap> Channels(Uri address) => new(
        new BasicHttpBinding(address.Scheme == Uri.UriSchemeHttps ? BasicHttpSecurityMode.Transport : BasicHttpSecurityMode.None)
        {
            SendTimeout = TimeSpan.FromSeconds(10),
            MaxReceivedMessageSize = 1024 * 1024,
        }, new EndpointAddress(new Uri(address, "WorkOrders.asmx")));

    public async Task<int> CreateAsync(NewWorkOrder order, CancellationToken stop) => (await CallAsync(soap => soap.CreateAsync(new CreateRequest
    {
        ServiceKey = Key(), externalId = order.ExternalId, site = order.Site, location = order.Location, title = order.Title,
        description = order.Description, priority = order.Priority,
    }))).CreateResult;

    public async Task<IReadOnlyList<WorkOrderView>> HistoryAsync(string site, string location, int max, CancellationToken stop)
    {
        var found = await CallAsync(soap => soap.FindByLocationAsync(new FindByLocationRequest { ServiceKey = Key(), site = site, location = location, max = max }));
        return [.. (found.FindByLocationResult ?? []).Select(order => new WorkOrderView(order.Number, order.Location, order.Title, order.Description ?? "",
            order.Status, DateTime.SpecifyKind(order.CreatedAt, DateTimeKind.Utc), order.ClosedAt, order.Resolution))];
    }

    private ServiceKey Key() => new() { Key = serviceKey, Tenant = tenant.Id };

    private async Task<T> CallAsync<T>(Func<IWorkOrdersSoap, Task<T>> call)
    {
        var channel = channels.CreateChannel();
        try
        {
            var result = await call(channel);
            ((IClientChannel)channel).Close();
            return result;
        }
        catch (Exception e) when (e is CommunicationException or TimeoutException)
        {
            ((IClientChannel)channel).Abort();
            LogFailed(e);
            throw new ProblemException(StatusCodes.Status503ServiceUnavailable, "The work-order system does not answer. Please try again later.");
        }
    }

    [LoggerMessage(LogLevel.Error, "A call to the work-order system failed")]
    private partial void LogFailed(Exception exception);
}

// The names below are those of the SOAP messages.
#pragma warning disable IDE1006, CA1002, CA1819, CA1056, CA2227

[ServiceContract(Namespace = Namespace)]
public interface IWorkOrdersSoap
{
    const string Namespace = "urn:plenum:workorders:v1";

    [OperationContract(Action = Namespace + "/Create", ReplyAction = "*"), XmlSerializerFormat(SupportFaults = true)]
    Task<CreateResponse> CreateAsync(CreateRequest request);

    [OperationContract(Action = Namespace + "/FindByLocation", ReplyAction = "*"), XmlSerializerFormat(SupportFaults = true)]
    Task<FindByLocationResponse> FindByLocationAsync(FindByLocationRequest request);
}

[XmlType(Namespace = IWorkOrdersSoap.Namespace)]
public sealed class ServiceKey
{
    [XmlElement(Order = 0)] public string Key { get; set; } = "";
    [XmlElement(Order = 1)] public string Tenant { get; set; } = "";
}

[MessageContract(WrapperName = "Create", WrapperNamespace = IWorkOrdersSoap.Namespace)]
public sealed class CreateRequest
{
    [MessageHeader(Namespace = IWorkOrdersSoap.Namespace)] public ServiceKey ServiceKey { get; set; } = new();
    [MessageBodyMember(Namespace = IWorkOrdersSoap.Namespace, Order = 0)] public string externalId { get; set; } = "";
    [MessageBodyMember(Namespace = IWorkOrdersSoap.Namespace, Order = 1)] public string site { get; set; } = "";
    [MessageBodyMember(Namespace = IWorkOrdersSoap.Namespace, Order = 2)] public string location { get; set; } = "";
    [MessageBodyMember(Namespace = IWorkOrdersSoap.Namespace, Order = 3)] public string title { get; set; } = "";
    [MessageBodyMember(Namespace = IWorkOrdersSoap.Namespace, Order = 4)] public string description { get; set; } = "";
    [MessageBodyMember(Namespace = IWorkOrdersSoap.Namespace, Order = 5)] public int priority { get; set; }
}

[MessageContract(WrapperName = "CreateResponse", WrapperNamespace = IWorkOrdersSoap.Namespace)]
public sealed class CreateResponse
{
    [MessageBodyMember(Namespace = IWorkOrdersSoap.Namespace, Order = 0)] public int CreateResult { get; set; }
}

[MessageContract(WrapperName = "FindByLocation", WrapperNamespace = IWorkOrdersSoap.Namespace)]
public sealed class FindByLocationRequest
{
    [MessageHeader(Namespace = IWorkOrdersSoap.Namespace)] public ServiceKey ServiceKey { get; set; } = new();
    [MessageBodyMember(Namespace = IWorkOrdersSoap.Namespace, Order = 0)] public string site { get; set; } = "";
    [MessageBodyMember(Namespace = IWorkOrdersSoap.Namespace, Order = 1)] public string location { get; set; } = "";
    [MessageBodyMember(Namespace = IWorkOrdersSoap.Namespace, Order = 2)] public int max { get; set; }
}

[MessageContract(WrapperName = "FindByLocationResponse", WrapperNamespace = IWorkOrdersSoap.Namespace)]
public sealed class FindByLocationResponse
{
    [MessageBodyMember(Namespace = IWorkOrdersSoap.Namespace, Order = 0), XmlArrayItem("WorkOrder")]
    public WorkOrder[]? FindByLocationResult { get; set; }
}

[XmlType(Namespace = IWorkOrdersSoap.Namespace)]
public sealed class WorkOrder
{
    [XmlElement(Order = 0)] public int Number { get; set; }
    [XmlElement(Order = 1)] public string? ExternalId { get; set; }
    [XmlElement(Order = 2)] public string? Site { get; set; }
    [XmlElement(Order = 3)] public string Location { get; set; } = "";
    [XmlElement(Order = 4)] public string Title { get; set; } = "";
    [XmlElement(Order = 5)] public string? Description { get; set; }
    [XmlElement(Order = 6)] public int Priority { get; set; }
    [XmlElement(Order = 7)] public string Status { get; set; } = "";
    [XmlElement(Order = 8)] public string? AssignedTo { get; set; }
    [XmlElement(Order = 9)] public DateTime CreatedAt { get; set; }
    [XmlElement(Order = 10, IsNullable = true)] public DateTime? ClosedAt { get; set; }
    [XmlElement(Order = 11)] public string? Resolution { get; set; }
}

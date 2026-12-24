using System;
using System.Collections.Generic;
using System.Web.Management;
using System.Web.Services;
using System.Web.Services.Protocols;
using System.Xml;

namespace Plenum.WorkOrders;

/// <summary>The SOAP header of every call: who is calling, and for which tenant.</summary>
public class ServiceKey : SoapHeader
{
    public string Key { get; set; }
    public string Tenant { get; set; }
}

/// <summary>The door for the Plenum platform. The contract is fixed, so names and order must stay as they are.</summary>
[WebService(Namespace = "urn:plenum:workorders:v1", Name = "WorkOrders")]
[WebServiceBinding(ConformsTo = WsiProfiles.BasicProfile1_1)]
public class WorkOrderService : WebService
{
    public ServiceKey ServiceKey { get; set; }

    [WebMethod(Description = "Creates a work order and returns its number. The same external id always gives the same number.")]
    [SoapHeader(nameof(ServiceKey))]
    public int Create(string externalId, string site, string location, string title, string description, int priority) =>
        Run(store => store.Create(
            Text(nameof(externalId), externalId, 100),
            Text(nameof(site), site, 100),
            Text(nameof(location), location, 100),
            Text(nameof(title), title, 200),
            Text(nameof(description), description, 2000, required: false),
            Number(nameof(priority), priority, 1, 3)));

    [WebMethod(Description = "Returns one work order.")]
    [SoapHeader(nameof(ServiceKey))]
    public WorkOrder Get(int number) =>
        Run(store => store.Get(number) ?? throw Fault($"There is no work order {number}."));

    [WebMethod(Description = "Returns the work orders for one place, newest first.")]
    [SoapHeader(nameof(ServiceKey))]
    public List<WorkOrder> FindByLocation(string site, string location, int max) =>
        Run(store => store.FindByLocation(
            Text(nameof(site), site, 100), Text(nameof(location), location, 100), Number(nameof(max), max, 1, 100)));

    private T Run<T>(Func<WorkOrderStore, T> call)
    {
        if (!Keys.AreEqual(ServiceKey?.Key ?? "", Settings.ServiceKey))
            throw Fault("The service key is missing or wrong.", "Client.Authentication");
        var tenant = Text("Tenant", ServiceKey.Tenant, 64);
        try
        {
            return call(new WorkOrderStore(tenant));
        }
        catch (Exception error) when (error is not SoapException)
        {
            new ServiceErrorEvent(this, error).Raise();
            throw Fault("The work-order system has a problem. Try again later.", "Server");
        }
    }

    private static string Text(string name, string value, int maxLength, bool required = true)
    {
        value = (value ?? "").Trim();
        if (required && value == "") throw Fault($"{name} is empty.");
        if (value.Length > maxLength) throw Fault($"{name} has {value.Length} characters. The limit is {maxLength}.");
        return value;
    }

    private static int Number(string name, int value, int min, int max) =>
        value >= min && value <= max ? value : throw Fault($"{name} is {value}. It must be from {min} to {max}.");

    private static SoapException Fault(string message, string code = "Client") =>
        new(message, new XmlQualifiedName(code, "http://schemas.xmlsoap.org/soap/envelope/"));

    // ASP.NET writes unhandled page errors to the Windows event log. This does the same for SOAP errors.
    private sealed class ServiceErrorEvent : WebRequestErrorEvent
    {
        public ServiceErrorEvent(object source, Exception error)
            : base("A SOAP call failed.", source, WebEventCodes.WebExtendedBase + 1, error) { }
    }
}

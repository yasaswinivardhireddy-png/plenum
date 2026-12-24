using System.Net;
using System.Text;
using System.Xml.Linq;

namespace Plenum.WorkOrders.Tests;

/// <summary>Calls the SOAP service the way the platform does: plain XML over HTTP.</summary>
public sealed class SoapClient(HttpClient http, string tenant, string key = Site.ServiceKey)
{
    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Ns = "urn:plenum:workorders:v1";

    public async Task<int> Create(string externalId, string title = "Room is too warm", string location = "Room 101",
        string site = "Harbor Point", string description = "The zone is 3 degrees above its setpoint.", int priority = 2) =>
        (int)await Call("Create", ("externalId", externalId), ("site", site), ("location", location), ("title", title),
            ("description", description), ("priority", priority));

    public Task<XElement> Get(int number) => Call("Get", ("number", number));

    public async Task<int[]> Find(string location, int max = 10, string site = "Harbor Point") =>
        [.. (await Call("FindByLocation", ("site", site), ("location", location), ("max", max)))
            .Elements(Ns + "WorkOrder").Select(order => (int)order.Element(Ns + "Number")!)];

    public Task<XElement> Call(string method, params (string Name, object Value)[] arguments) => Send(method, new XElement(Soap + "Envelope",
        new XElement(Soap + "Header",
            new XElement(Ns + "ServiceKey", new XElement(Ns + "Key", key), new XElement(Ns + "Tenant", tenant))),
        new XElement(Soap + "Body",
            new XElement(Ns + method, arguments.Select(argument => new XElement(Ns + argument.Name, argument.Value))))).ToString());

    /// <summary>Returns the result element, or throws the fault.</summary>
    public async Task<XElement> Send(string method, string envelope)
    {
        using var content = new StringContent(envelope, Encoding.UTF8, "text/xml");
        content.Headers.Add("SOAPAction", $"\"{Ns}/{method}\"");
        using var response = await http.PostAsync("WorkOrders.asmx", content, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var body = XDocument.Parse(text).Root!.Element(Soap + "Body")!;
        if (body.Element(Soap + "Fault") is { } fault)
            throw new SoapFault(response.StatusCode, (string)fault.Element("faultcode")!, (string)fault.Element("faultstring")!, text);
        return body.Element(Ns + (method + "Response"))!.Element(Ns + (method + "Result"))!;
    }
}

public sealed class SoapFault(HttpStatusCode status, string code, string message, string envelope) : Exception(message)
{
    public HttpStatusCode Status => status;
    public string Code => code;
    public string Envelope => envelope;
}

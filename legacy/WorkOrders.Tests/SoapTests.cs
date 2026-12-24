using System.Net;
using System.Xml.Linq;

namespace Plenum.WorkOrders.Tests;

public sealed class SoapTests(Site site)
{
    private readonly string tenant = "tenant-" + Guid.NewGuid().ToString("N");

    private SoapClient Soap => new(site.Http, tenant);

    [Fact]
    public async Task Create_and_get_return_the_order_in_the_shape_of_the_contract()
    {
        var number = await Soap.Create("alarm-1", title: "Too warm", description: "First line\nSecond line", priority: 1);
        var order = await Soap.Get(number);

        Assert.Equal(["Number", "ExternalId", "Site", "Location", "Title", "Description", "Priority", "Status", "AssignedTo",
            "CreatedAt", "ClosedAt", "Resolution"], order.Elements().Select(element => element.Name.LocalName));
        Assert.Equal(number, (int)Field(order, "Number"));
        Assert.Equal("alarm-1", (string)Field(order, "ExternalId"));
        Assert.Equal("Harbor Point", (string)Field(order, "Site"));
        Assert.Equal("Room 101", (string)Field(order, "Location"));
        Assert.Equal("Too warm", (string)Field(order, "Title"));
        Assert.Equal("First line\nSecond line", (string)Field(order, "Description"));
        Assert.Equal(1, (int)Field(order, "Priority"));
        Assert.Equal("Open", (string)Field(order, "Status"));
        Assert.Equal("", (string)Field(order, "AssignedTo"));
        Assert.Equal("", (string)Field(order, "Resolution"));
        Assert.EndsWith("Z", (string)Field(order, "CreatedAt"));
        Assert.Equal(DateTime.UtcNow, ((DateTime)Field(order, "CreatedAt")).ToUniversalTime(), TimeSpan.FromMinutes(1));
        Assert.Equal("true", (string)Field(order, "ClosedAt").Attribute(XName.Get("nil", "http://www.w3.org/2001/XMLSchema-instance"))!);
    }

    [Fact]
    public async Task A_repeated_create_returns_the_same_number_and_changes_nothing()
    {
        var first = await Soap.Create("alarm-1", title: "First");
        var second = await Soap.Create("alarm-1", title: "Second");
        var other = await Soap.Create("ALARM-1");

        Assert.Equal(first, second);
        Assert.NotEqual(first, other); // external ids are case-sensitive
        Assert.Equal("First", (string)Field(await Soap.Get(first), "Title"));
    }

    [Fact]
    public async Task Twenty_parallel_creates_make_one_order()
    {
        var numbers = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => Soap.Create("alarm-1"))));

        Assert.Single(numbers.Distinct());
        Assert.Equal(1, await site.RunSql($"SELECT COUNT(*) FROM dbo.WorkOrders WHERE TenantId = '{tenant}'"));
    }

    [Fact]
    public async Task Find_returns_the_newest_orders_of_one_place_first()
    {
        var numbers = new List<int>();
        for (var i = 0; i < 4; i++) numbers.Add(await Soap.Create($"alarm-{i}", location: "Room 7"));
        await Soap.Create("elsewhere", location: "Room 8");

        Assert.Equal([numbers[3], numbers[2], numbers[1]], await Soap.Find("Room 7", max: 3));
        Assert.Empty(await Soap.Find("Room 9"));
    }

    [Theory]
    [InlineData("wrong")]
    [InlineData("")]
    public async Task A_wrong_key_is_refused(string key)
    {
        var fault = await Assert.ThrowsAsync<SoapFault>(() => new SoapClient(site.Http, tenant, key).Create("alarm-1"));

        Assert.Equal(HttpStatusCode.InternalServerError, fault.Status); // SOAP 1.1 sends every fault with 500
        Assert.Equal("soap:Client.Authentication", fault.Code);
        Assert.Equal("The service key is missing or wrong.", fault.Message);
        Assert.Equal(0, await site.RunSql($"SELECT COUNT(*) FROM dbo.WorkOrders WHERE TenantId = '{tenant}'"));
    }

    [Fact]
    public async Task A_call_without_the_header_is_refused()
    {
        var fault = await Assert.ThrowsAsync<SoapFault>(() => Soap.Send("Get", """
            <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/">
              <s:Body><Get xmlns="urn:plenum:workorders:v1"><number>1001</number></Get></s:Body>
            </s:Envelope>
            """));

        Assert.Equal("soap:Client.Authentication", fault.Code);
    }

    [Theory]
    [InlineData("", "Title", 2, "externalId is empty.")]
    [InlineData("alarm-1", "   ", 2, "title is empty.")]
    [InlineData("alarm-1", "Title", 0, "priority is 0. It must be from 1 to 3.")]
    [InlineData("alarm-1", "Title", 4, "priority is 4. It must be from 1 to 3.")]
    public async Task Invalid_input_is_refused_with_a_clear_fault(string externalId, string title, int priority, string message)
    {
        var fault = await Assert.ThrowsAsync<SoapFault>(() => Soap.Create(externalId, title, priority: priority));

        Assert.Equal("soap:Client", fault.Code);
        Assert.Equal(message, fault.Message);
    }

    [Fact]
    public async Task Text_that_is_too_long_is_refused_and_not_cut_off()
    {
        var fault = await Assert.ThrowsAsync<SoapFault>(() => Soap.Create("alarm-1", title: new string('x', 201)));

        Assert.Equal("title has 201 characters. The limit is 200.", fault.Message);
        await Soap.Create("alarm-1", title: new string('x', 200), description: new string('y', 2000));
    }

    [Fact]
    public async Task A_broken_message_gets_a_fault_without_a_stack_trace()
    {
        var fault = await Assert.ThrowsAsync<SoapFault>(() => Soap.Call("Get", ("number", "abc")));

        Assert.Equal("soap:Client", fault.Code);
        AssertNoInternals(fault);
    }

    [Fact]
    public async Task A_broken_database_gives_a_fault_without_internals()
    {
        using var broken = await site.StartAnother(database: "DoesNotExist");

        var fault = await Assert.ThrowsAsync<SoapFault>(() => new SoapClient(broken.Http, tenant).Create("alarm-1"));

        Assert.Equal("soap:Server", fault.Code);
        Assert.Equal("The work-order system has a problem. Try again later.", fault.Message);
        AssertNoInternals(fault);
        var page = await new Browser(broken.Http, tenant).Get("Default.aspx");
        Assert.Equal(HttpStatusCode.InternalServerError, page.Status);
        Assert.Contains("The problem is on our side.", page.Text);
        Assert.DoesNotContain("DoesNotExist", page.Html);
    }

    [Fact]
    public async Task Tenants_do_not_see_each_other()
    {
        var number = await Soap.Create("alarm-1");
        var stranger = new SoapClient(site.Http, tenant + "-other");

        var fault = await Assert.ThrowsAsync<SoapFault>(() => stranger.Get(number));
        Assert.Equal($"There is no work order {number}.", fault.Message);
        Assert.Empty(await stranger.Find("Room 101"));
        Assert.NotEqual(number, await stranger.Create("alarm-1")); // external ids are unique per tenant only
        Assert.Equal([number], await Soap.Find("Room 101"));
    }

    private static void AssertNoInternals(SoapFault fault)
    {
        Assert.DoesNotContain("   at ", fault.Envelope);
        Assert.DoesNotContain(".cs:", fault.Envelope);
        Assert.DoesNotContain("SqlException", fault.Envelope);
    }

    private static XElement Field(XElement order, string name) => order.Element(order.Name.Namespace + name)!;
}

using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Plenum.Api;
using Plenum.Api.Security;
using Plenum.Api.Services;
using Plenum.Data;

namespace Plenum.WorkOrders.Tests;

/// <summary>The new platform and this application together: its SOAP client and its proxy against the real site.</summary>
public sealed class PlatformTests(Site site)
{
    private static readonly NewWorkOrder Order =
        new("alarm-17", "Meridian Tower A", "Board room", "Board room: too warm", "27.0 °C & rising <b>fast</b>", 1);

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private readonly string tenant = "t" + Guid.NewGuid().ToString("N")[..10];

    [Fact]
    public async Task Platform_orders_work_and_reads_the_history_over_SOAP()
    {
        var soap = Soap(Site.ServiceKey, tenant);
        var number = await soap.CreateAsync(Order, Stop);
        Assert.Equal(number, await soap.CreateAsync(Order, Stop));
        await soap.CreateAsync(Order with { ExternalId = "alarm-18", Title = "Second" }, Stop);

        var history = await soap.HistoryAsync(Order.Site, Order.Location, 20, Stop);
        Assert.Equal(["Second", Order.Title], history.Select(order => order.Title));
        Assert.Equal((number, Order.Description, "Open", null), (history[1].Number, history[1].Description, history[1].Status, history[1].ClosedAt));
        Assert.InRange(history[1].CreatedAt, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(1));
        Assert.Empty(await Soap(Site.ServiceKey, "somebody-else").HistoryAsync(Order.Site, Order.Location, 20, Stop));

        var refused = await Assert.ThrowsAsync<ProblemException>(() => Soap("wrong key", tenant).CreateAsync(Order, Stop));
        Assert.Equal(503, refused.Status);
    }

    [Fact]
    public async Task People_use_the_portal_through_the_proxy_of_the_platform()
    {
        var number = await Soap(Site.ServiceKey, tenant).CreateAsync(Order, Stop);
        await using var platform = await StartPlatform();
        var address = platform.Urls.Single();

        using var stranger = Client(address);
        Assert.Equal(HttpStatusCode.Redirect, (await stranger.GetAsync("/workorders/", Stop)).StatusCode);

        using var http = Client(address);
        (await http.PostAsync($"/sign-in/{tenant}/Operator", null, Stop)).EnsureSuccessStatusCode();
        var person = new Browser(http, tenant);
        var page = await person.Get($"/workorders/WorkOrder.aspx?number={number}");
        Assert.Contains("Board room: too warm", page.Text);
        Assert.DoesNotContain("<b>fast", page.Html);

        // The address in the browser must stay below /workorders/, also after a form has been sent.
        Assert.False(page.Action.StartsWith('/'));
        var sent = await person.Press(page with { Html = page.Html.Replace(page.Action, "/workorders/" + page.Action.TrimStart('.', '/')) }, "AssignButton", ("Assignee", "Ravi"));
        Assert.Equal(HttpStatusCode.SeeOther, sent.Status);
        Assert.False(sent.Location!.StartsWith('/'));
        Assert.Contains("Ravi", (await person.Get("/workorders/" + sent.Location)).Text);
    }

    [Fact]
    public async Task Nobody_can_send_the_identity_headers_through_the_proxy()
    {
        var number = await Soap(Site.ServiceKey, tenant).CreateAsync(Order, Stop);
        await using var platform = await StartPlatform();
        using var http = Client(platform.Urls.Single());
        (await http.PostAsync("/sign-in/another-tenant/Viewer", null, Stop)).EnsureSuccessStatusCode();

        // This browser sends perfectly signed headers of the other tenant's administrator. The proxy replaces them.
        var attacker = new Browser(http, tenant, "admin@example.com", "Admin");
        Assert.Equal(HttpStatusCode.NotFound, (await attacker.Get($"/workorders/WorkOrder.aspx?number={number}")).Status);
        Assert.Empty((await attacker.Get("/workorders/Default.aspx")).Rows);
    }

    private SoapWorkOrders Soap(string key, string forTenant) =>
        new(SoapWorkOrders.Channels(site.Http.BaseAddress!), key, new FixedTenant(forTenant), NullLogger<SoapWorkOrders>.Instance);

    private static HttpClient Client(string address) => new(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(address) };

    // Only the parts of the platform that matter here: its sign-in cookie and its proxy.
    private async Task<WebApplication> StartPlatform()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options => (options.Cookie.Name, options.LoginPath) = (Cookies.Name, "/"));
        builder.Services.AddAuthorizationBuilder().AddPolicy(WorkOrderProxy.Policy, policy => policy.RequireAuthenticatedUser());
        builder.Services.AddWorkOrderProxy(site.Http.BaseAddress!, Site.ProxyKey);
        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapPost("/sign-in/{tenantId}/{role}", (string tenantId, string role, HttpContext http) => http.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity(
            [new(PlenumClaims.Tenant, tenantId), new(PlenumClaims.Role, role), new(PlenumClaims.Email, $"{role}@{tenantId}.example")], "test"))));
        app.MapReverseProxy();
        await app.StartAsync(Stop);
        return app;
    }

    private sealed record FixedTenant(string Id) : ITenant;
}

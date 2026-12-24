using System.Net;

namespace Plenum.WorkOrders.Tests;

public sealed class SecurityTests(Site site)
{
    private readonly string tenant = "tenant-" + Guid.NewGuid().ToString("N");

    private SoapClient Soap => new(site.Http, tenant);
    private Browser Browser => new(site.Http, tenant);

    [Fact]
    public async Task A_page_needs_a_fresh_and_correct_signature()
    {
        await Expect(HttpStatusCode.OK, request => Browser.Sign(request, DateTimeOffset.UtcNow.AddSeconds(-30)));
        await Expect(HttpStatusCode.Unauthorized, request => Browser.Sign(request, DateTimeOffset.UtcNow.AddSeconds(-61)));
        await Expect(HttpStatusCode.Unauthorized, request => Browser.Sign(request, DateTimeOffset.UtcNow.AddSeconds(120)));
        await Expect(HttpStatusCode.Unauthorized, request => Browser.Sign(request, DateTimeOffset.UtcNow, "wrong key"));
        await Expect(HttpStatusCode.Unauthorized, request => request.Headers.Remove("X-Plenum-Signature"));
        await Expect(HttpStatusCode.Unauthorized, request => request.Headers.Clear());
        // The signature covers every header, the method and the path.
        await Expect(HttpStatusCode.Unauthorized, request => Replace(request, "X-Plenum-Role", "Admin"));
        await Expect(HttpStatusCode.Unauthorized, request => Replace(request, "X-Plenum-Tenant", "another"));
        await Expect(HttpStatusCode.Unauthorized, request => Replace(request, "X-Plenum-User", "Zoe"));
        await Expect(HttpStatusCode.Unauthorized, request => request.Method = HttpMethod.Post);
        await Expect(HttpStatusCode.Unauthorized, request => request.RequestUri = new Uri("WorkOrder.aspx", UriKind.Relative));

        async Task Expect(HttpStatusCode status, Action<HttpRequestMessage> change) =>
            Assert.Equal(status, (await Browser.Send(HttpMethod.Get, "Default.aspx", change: change)).Status);
        static void Replace(HttpRequestMessage request, string name, string value)
        {
            request.Headers.Remove(name);
            request.Headers.Add(name, value);
        }
    }

    [Theory]
    [InlineData("Content/plenum.css", HttpStatusCode.OK)]
    [InlineData("", HttpStatusCode.Unauthorized)]
    [InlineData("nothing.txt", HttpStatusCode.Unauthorized)]
    [InlineData("Web.config", HttpStatusCode.Unauthorized)]
    [InlineData("Default.aspx/WorkOrders.asmx", HttpStatusCode.Unauthorized)]
    [InlineData("Default.aspx?x=/Content/", HttpStatusCode.Unauthorized)]
    [InlineData("Content/../Default.aspx", HttpStatusCode.Unauthorized)]
    [InlineData("Content/%2e%2e/Default.aspx", HttpStatusCode.Unauthorized)]
    [InlineData("WorkOrders.asmx/../Default.aspx", HttpStatusCode.Unauthorized)]
    public async Task Only_static_content_is_open_without_a_signature(string path, HttpStatusCode expected)
    {
        var address = new Uri(site.Http.BaseAddress + path, new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true });
        using var response = await site.Http.GetAsync(address, TestContext.Current.CancellationToken);
        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData("Viewer")]
    [InlineData("Agent")]
    public async Task Readers_have_no_buttons_and_cannot_post(string role)
    {
        var number = await Soap.Create("1");
        var address = $"WorkOrder.aspx?number={number}";
        // The same person was an operator a moment ago, so the form, its view state and its buttons are real.
        var form = await Browser.Get(address);
        var reader = new Browser(site.Http, tenant, role: role);

        var page = await reader.Get(address);
        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.DoesNotContain("type=\"submit\"", page.Html);

        var answers = new[]
        {
            await reader.Press(form, "AssignButton", ("Assignee", "Mallory")),
            await reader.Press(form, "CloseButton", ("Resolution", "Mallory")),
            await reader.Press(page, "CloseButton", ("Resolution", "Mallory"))
        };
        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.Forbidden, answer.Status));
        Assert.Contains("You cannot change work orders", answers[0].Text);
        await AssertUntouched(number);
    }

    [Theory]
    [InlineData("Viewer")]
    [InlineData("Operator")]
    public async Task A_link_cannot_change_anything(string role)
    {
        var number = await Soap.Create("1");
        var form = await Browser.Get($"WorkOrder.aspx?number={number}");
        // Web Forms accepts a form in the query string too, so this link would press the button.
        form.Fields["ctl00$Main$AssignButton"] = "Assign";
        form.Fields["ctl00$Main$Assignee"] = "Mallory";
        var query = await new FormUrlEncodedContent(form.Fields).ReadAsStringAsync(TestContext.Current.CancellationToken);

        var answer = await new Browser(site.Http, tenant, role: role).Get($"WorkOrder.aspx?number={number}&{query}");

        Assert.Equal(HttpStatusCode.OK, answer.Status);
        await AssertUntouched(number);
    }

    [Fact]
    public async Task A_form_works_only_for_the_person_who_opened_it()
    {
        var number = await Soap.Create("1");
        var form = await Browser.Get($"WorkOrder.aspx?number={number}");

        var answer = await new Browser(site.Http, tenant, "Zoe").Press(form, "AssignButton", ("Assignee", "Mallory"));

        Assert.Equal(HttpStatusCode.BadRequest, answer.Status);
        Assert.Contains("This form is no longer valid", answer.Text);
        await AssertUntouched(number);
    }

    [Fact]
    public async Task Another_tenant_can_neither_read_nor_change_an_order()
    {
        var number = await Soap.Create("1", title: "Secret title");
        var stranger = new Browser(site.Http, tenant + "-other"); // the same user name, but another customer
        var own = await new SoapClient(site.Http, tenant + "-other").Create("1");

        var page = await stranger.Get($"WorkOrder.aspx?number={number}");
        Assert.Equal(HttpStatusCode.NotFound, page.Status);
        Assert.DoesNotContain("Secret title", page.Html);
        Assert.Equal([own], (await stranger.Get("Default.aspx")).Rows);

        var form = await stranger.Get($"WorkOrder.aspx?number={own}");
        var answer = await stranger.Press(form with { Html = form.Html.Replace($"number={own}", $"number={number}") }, "AssignButton", ("Assignee", "Mallory"));
        Assert.Equal(HttpStatusCode.NotFound, answer.Status);
        await AssertUntouched(number);
    }

    [Fact]
    public async Task Markup_in_an_order_is_shown_as_text()
    {
        const string attack = "<script>alert(1)</script><img src=x onerror=alert(2)>\"'";
        var number = await Soap.Create("1", title: attack, location: attack, site: attack, description: attack);

        foreach (var page in new[] { await Browser.Get("Default.aspx"), await Browser.Get($"WorkOrder.aspx?number={number}") })
        {
            Assert.Equal(HttpStatusCode.OK, page.Status);
            Assert.DoesNotContain("<script", page.Html);
            Assert.DoesNotContain("<img", page.Html);
            Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", page.Html);
        }
    }

    [Fact]
    public async Task Html_in_a_form_is_refused_with_a_clear_message()
    {
        var number = await Soap.Create("1");
        var form = await Browser.Get($"WorkOrder.aspx?number={number}");

        var answer = await Browser.Press(form, "AssignButton", ("Assignee", "<script>alert(1)</script>"));

        Assert.Equal(HttpStatusCode.BadRequest, answer.Status);
        Assert.Contains("This text is not allowed", answer.Text);
        await AssertUntouched(number);
    }

    [Theory]
    [InlineData("'; DROP TABLE dbo.WorkOrders; --")]
    [InlineData("' OR '1'='1")]
    [InlineData("%")]
    public async Task Sql_in_search_and_sort_does_nothing(string attack)
    {
        var number = await Soap.Create("1");
        var text = Uri.EscapeDataString(attack);

        Assert.Empty((await Browser.Get($"Default.aspx?q={text}")).Rows);
        Assert.Equal([number], (await Browser.Get($"Default.aspx?sort={text}&dir={text}&status={text}&page={text}")).Rows);
        Assert.Equal([number], await Soap.Find("Room 101"));
        Assert.Empty(await Soap.Find(attack));
    }

    [Fact]
    public async Task View_state_is_encrypted_and_cannot_be_changed()
    {
        var number = await Soap.Create("1");
        var form = await Browser.Get($"WorkOrder.aspx?number={number}");
        var state = Convert.FromBase64String(form.Fields["__VIEWSTATE"]);
        Assert.True(form.Fields.ContainsKey("__VIEWSTATEENCRYPTED"));

        state[^1] ^= 1;
        form.Fields["__VIEWSTATE"] = Convert.ToBase64String(state);
        var answer = await Browser.Press(form, "AssignButton", ("Assignee", "Mallory"));

        Assert.Equal(HttpStatusCode.BadRequest, answer.Status);
        await AssertUntouched(number);
    }

    [Fact]
    public async Task Every_answer_has_the_security_headers_and_no_version()
    {
        foreach (var path in new[] { "Default.aspx", "WorkOrder.aspx?number=1", "Content/workorders.css" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            Browser.Sign(request, DateTimeOffset.UtcNow);
            using var response = await site.Http.SendAsync(request, TestContext.Current.CancellationToken);

            var policy = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
            Assert.Contains("default-src 'none'", policy);
            Assert.Contains("frame-ancestors 'none'", policy);
            Assert.DoesNotContain("unsafe", policy);
            Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
            foreach (var name in new[] { "Server", "X-Powered-By", "X-AspNet-Version", "Set-Cookie" })
                Assert.False(response.Headers.Contains(name), $"{path} sends {name}.");
        }
    }

    [Theory]
    [InlineData("", "key")]
    [InlineData("key", " ")]
    public async Task The_site_does_not_start_with_an_empty_key(string serviceKey, string proxyKey)
    {
        using var broken = await site.StartAnother(serviceKey, proxyKey);
        using var response = await broken.Http.GetAsync("Content/workorders.css", TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("PLENUM_WORKORDERS", text);
    }

    private async Task AssertUntouched(int number) =>
        Assert.Equal("Open||", await site.RunSql($"SELECT CONCAT(Status, '|', AssignedTo, '|', Resolution) FROM dbo.WorkOrders WHERE Number = {number}"));
}

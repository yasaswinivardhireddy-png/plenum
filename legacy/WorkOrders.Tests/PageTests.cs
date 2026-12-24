using System.Net;
using System.Text.RegularExpressions;

namespace Plenum.WorkOrders.Tests;

public sealed partial class PageTests(Site site)
{
    private readonly string tenant = "tenant-" + Guid.NewGuid().ToString("N");

    private SoapClient Soap => new(site.Http, tenant);
    private Browser Browser => new(site.Http, tenant);

    [Fact]
    public async Task The_list_comes_in_pages_with_the_newest_order_first()
    {
        var numbers = await CreateMany(45);

        var first = await Browser.Get("Default.aspx");
        var last = await Browser.Get("Default.aspx?page=3");
        var beyond = await Browser.Get("Default.aspx?page=99");

        Assert.Equal(numbers.Reverse().Take(20), first.Rows);
        Assert.Contains("Page 1 of 3, 45 work orders", first.Text);
        Assert.Equal(numbers.Take(5).Reverse(), last.Rows);
        Assert.Contains("Page 1 of 3", (await Browser.Follow(beyond)).Text);
    }

    [Fact]
    public async Task Every_listed_column_can_sort_in_both_directions()
    {
        var a = await Soap.Create("1", title: "Alpha", location: "Room 3", priority: 3);
        var b = await Soap.Create("2", title: "bravo", location: "Room 1", priority: 1);
        var c = await Soap.Create("3", title: "Charlie", location: "Room 2", priority: 2);
        await Assign(b, "Zoe");
        await Assign(c, "Adam");
        await Close(c);

        foreach (var (column, ascending) in new[]
        {
            ("Number", new[] { a, b, c }), ("Title", [a, b, c]), ("Site", [b, c, a]), ("Priority", [b, c, a]),
            ("Status", [a, b, c]), ("AssignedTo", [a, c, b]), ("CreatedAt", [a, b, c])
        })
        {
            Assert.Equal(ascending, (await Browser.Get($"Default.aspx?sort={column}&dir=asc")).Rows);
            var descending = await Browser.Get($"Default.aspx?sort={column}&dir=desc");
            Assert.Equal(ascending.Reverse(), descending.Rows);
            Assert.Contains("aria-sort=\"descending\"", descending.Html);
        }
    }

    [Fact]
    public async Task Search_and_status_filter_work_together_through_a_real_form_post()
    {
        var match = await Soap.Create("1", title: "Damper 100% open");
        await Soap.Create("2", title: "Damper 1000 open");
        await Assign(await Soap.Create("3", title: "Damper 100% open"), "Zoe");

        var answer = await Browser.Press(await Browser.Get("/"), "FilterButton", ("Search", " damper 100% "), ("Status", "Open"));
        Assert.Equal("Default.aspx?status=Open&q=damper+100%25&sort=Number&dir=desc&page=1", answer.Location);

        var list = await Browser.Follow(answer);
        Assert.Equal([match], list.Rows);
        Assert.Equal("damper 100%", list.Fields["ctl00$Main$Search"]);
        Assert.Equal([match], (await Browser.Get($"Default.aspx?q={match}")).Rows);
    }

    [Fact]
    public async Task An_empty_list_says_why_it_is_empty()
    {
        Assert.Contains("There are no work orders yet.", (await Browser.Get("Default.aspx")).Text);
        await Soap.Create("1");
        Assert.Contains("No work order matches your search.", (await Browser.Get("Default.aspx?q=nothing")).Text);
    }

    [Fact]
    public async Task An_operator_assigns_and_closes_an_order()
    {
        var number = await Soap.Create("1", title: "Fan is loud");
        var page = await Browser.Get($"WorkOrder.aspx?number={number}");
        Assert.Contains("Fan is loud", page.Text);

        page = await Browser.Follow(await Browser.Press(page, "AssignButton", ("Assignee", "Zoe Müller")));
        Assert.Contains("The work order is assigned to Zoe Müller.", page.Text);
        Assert.Equal("Zoe Müller", page.Fields["ctl00$Main$Assignee"]);

        page = await Browser.Follow(await Browser.Press(page, "CloseButton", ("Resolution", " Bearing\u0001 replaced.\r\nFan is quiet. ")));
        Assert.Contains("The work order is closed.", page.Text);
        Assert.Contains("Bearing replaced.\nFan is quiet.", page.Html);
        Assert.DoesNotContain("CloseButton", page.Html);

        var order = await Soap.Get(number);
        Assert.Equal("Closed", (string)order.Element(order.Name.Namespace + "Status")!);
        Assert.Equal("Bearing replaced.\nFan is quiet.", (string)order.Element(order.Name.Namespace + "Resolution")!);
        Assert.EndsWith("Z", (string)order.Element(order.Name.Namespace + "ClosedAt")!);
    }

    [Theory]
    [InlineData("CloseButton", "Resolution", "Describe what was done, then close the work order.")]
    [InlineData("AssignButton", "Assignee", "Enter a name.")]
    public async Task Required_fields_are_checked_on_the_server(string button, string field, string message)
    {
        var number = await Soap.Create("1");
        var page = await Browser.Get($"WorkOrder.aspx?number={number}");
        Assert.Matches("<textarea [^>]*required=\"required\"", page.Html); // the check in the browser

        var answer = await Browser.Press(page, button, (field, "  "));

        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Contains(message, answer.Text);
        Assert.Contains("aria-invalid=\"true\"", answer.Html);
        Assert.Equal("Open", await Status(number));
    }

    [Fact]
    public async Task A_change_by_somebody_else_is_not_overwritten()
    {
        var number = await Soap.Create("1");
        var stale = await Browser.Get($"WorkOrder.aspx?number={number}");
        await Assign(number, "Zoe");

        var answer = await Browser.Press(stale, "AssignButton", ("Assignee", "Adam"));
        Assert.Contains("Somebody else changed this work order", answer.Text);
        Assert.Equal("Zoe", await AssignedTo(number));

        await Browser.Follow(await Browser.Press(answer, "AssignButton", ("Assignee", "Adam")));
        Assert.Equal("Adam", await AssignedTo(number));
    }

    [Fact]
    public async Task An_unknown_order_gives_a_friendly_404()
    {
        foreach (var path in new[] { "WorkOrder.aspx?number=1", "WorkOrder.aspx?number=abc", "WorkOrder.aspx", "nothing.aspx", "nothing.txt", "nothing" })
        {
            var page = await Browser.Get(path);
            Assert.Equal(HttpStatusCode.NotFound, page.Status);
            Assert.Contains("There is no such page or work order.", page.Text);
        }
    }

    /// <summary>
    /// The browser sees the site under /workorders/ and the site does not know that. And the content security policy
    /// allows no script, so the pages must work without any.
    /// </summary>
    [Fact]
    public async Task All_addresses_are_relative_and_there_is_no_script()
    {
        var numbers = await CreateMany(21);
        var pages = new List<PageResult>
        {
            await Browser.Get("/"), await Browser.Get("Default.aspx?page=2"),
            await Browser.Get($"WorkOrder.aspx?number={numbers[0]}"), await Browser.Get("nothing.aspx")
        };
        pages.Add(await Browser.Press(pages[2], "AssignButton", ("Assignee", "")));
        pages.Add(await Browser.Press(pages[0], "FilterButton", ("Search", ""), ("Status", "")));
        pages.Add(await Browser.Press(pages[2], "AssignButton", ("Assignee", "Zoe")));

        var addresses = pages.SelectMany(page => Addresses().Matches(page.Html).Select(match => match.Groups[1].Value))
            .Concat(pages.Select(page => page.Location).OfType<string>()).ToList();

        Assert.True(addresses.Count > 50, $"Only {addresses.Count} addresses found.");
        Assert.All(addresses, address => Assert.DoesNotMatch(@"^\s*(/|\\|\.\.|[a-z]+:)", address));
        Assert.All(pages, page => Assert.DoesNotMatch(@"<script|<[^>]* on[a-z]+=|<[^>]* style=", page.Html));
    }

    private async Task<int[]> CreateMany(int count)
    {
        var numbers = new int[count];
        for (var i = 0; i < count; i++) numbers[i] = await Soap.Create($"many-{i}");
        return numbers;
    }

    private async Task Assign(int number, string name) => await Browser.Follow(
        await Browser.Press(await Browser.Get($"WorkOrder.aspx?number={number}"), "AssignButton", ("Assignee", name)));

    private async Task Close(int number) => await Browser.Follow(
        await Browser.Press(await Browser.Get($"WorkOrder.aspx?number={number}"), "CloseButton", ("Resolution", "Done")));

    private Task<object?> Status(int number) => site.RunSql($"SELECT Status FROM dbo.WorkOrders WHERE Number = {number}");

    private Task<object?> AssignedTo(int number) => site.RunSql($"SELECT AssignedTo FROM dbo.WorkOrders WHERE Number = {number}");

    [GeneratedRegex("(?:href|src|action)=\"([^\"]*)\"")] private static partial Regex Addresses();
}

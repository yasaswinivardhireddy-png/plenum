using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Plenum.WorkOrders.Tests;

/// <summary>One signed-in person. Plays both the browser and the platform's proxy, which signs every request.</summary>
public sealed class Browser(HttpClient http, string tenant, string user = "Kim", string role = "Operator")
{
    // Web Forms sends other HTML, without its scripts, to clients that it does not know.
    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36 Edg/143.0.0.0";

    public Task<PageResult> Get(string path) => Send(HttpMethod.Get, path);

    /// <summary>Fills in the fields of a page and presses one of its buttons, view state included.</summary>
    public Task<PageResult> Press(PageResult page, string button, params (string Name, string Value)[] fields)
    {
        var form = new Dictionary<string, string>(page.Fields) { ["ctl00$Main$" + button] = button };
        foreach (var (name, value) in fields) form["ctl00$Main$" + name] = value;
        return Send(HttpMethod.Post, page.Action, new FormUrlEncodedContent(form));
    }

    /// <summary>Follows a redirect the way a browser does: relative to the page that answered.</summary>
    public Task<PageResult> Follow(PageResult page)
    {
        Assert.Equal(HttpStatusCode.SeeOther, page.Status);
        return Get(page.Location!);
    }

    public async Task<PageResult> Send(HttpMethod method, string path, HttpContent? content = null, Action<HttpRequestMessage>? change = null)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        request.Headers.Add("User-Agent", UserAgent);
        Sign(request, DateTimeOffset.UtcNow);
        change?.Invoke(request);
        using var response = await http.SendAsync(request, TestContext.Current.CancellationToken);
        return new PageResult(response.StatusCode, response.Headers.Location?.OriginalString,
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>Written from the contract and not from the code of the site, so a difference shows up.</summary>
    public void Sign(HttpRequestMessage request, DateTimeOffset time, string key = Site.ProxyKey)
    {
        var path = new Uri(http.BaseAddress!, request.RequestUri!).PathAndQuery;
        var seconds = time.ToUnixTimeSeconds().ToString();
        var text = $"{tenant}\n{user}\n{role}\n{seconds}\n{request.Method}\n{path}";
        var signature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(text));
        foreach (var (name, value) in new[] { ("Tenant", tenant), ("User", user), ("Role", role), ("Time", seconds),
            ("Signature", Convert.ToBase64String(signature)) })
        {
            request.Headers.Remove("X-Plenum-" + name);
            request.Headers.Add("X-Plenum-" + name, value);
        }
    }
}

public sealed partial record PageResult(HttpStatusCode Status, string? Location, string Html)
{
    /// <summary>The page as people read it: without tags, with entities decoded.</summary>
    public string Text { get; } = WebUtility.HtmlDecode(Spaces().Replace(Tags().Replace(Html, " "), " "));

    /// <summary>Hidden fields and the texts already in the form: what a browser would send back.</summary>
    public Dictionary<string, string> Fields { get; } = Inputs().Matches(Html)
        .Select(match => match.Value)
        .Where(tag => !tag.Contains("type=\"submit\""))
        .ToDictionary(tag => Attribute(tag, "name"), tag => Attribute(tag, "value"));

    /// <summary>Where the form of the page is sent.</summary>
    public string Action => WebUtility.HtmlDecode(Regex.Match(Html, "<form [^>]*action=\"([^\"]*)\"").Groups[1].Value);

    /// <summary>The numbers of the orders in the list, from top to bottom.</summary>
    public int[] Rows => [.. Regex.Matches(Html, @"WorkOrder\.aspx\?number=(\d+)").Select(match => int.Parse(match.Groups[1].Value))];

    private static string Attribute(string tag, string name) =>
        WebUtility.HtmlDecode(Regex.Match(tag, $" {name}=\"([^\"]*)\"").Groups[1].Value);

    [GeneratedRegex("<[^>]*>")] private static partial Regex Tags();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex("<input [^>]*>")] private static partial Regex Inputs();
}

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Plenum.Api;
using Plenum.Data;

namespace Plenum.IntegrationTests;

/// <summary>The server-rendered pages, used the way a browser uses them: with a cookie and forms.</summary>
public sealed partial class AdminPageTests(Platform platform)
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Adds_a_user_changes_the_role_and_takes_access_away_at_once()
    {
        using var admin = await BrowserAsync(Roles.Admin);
        var email = $"new-{Guid.NewGuid():N}@{platform.North}.example";
        var added = await SubmitAsync(admin, "/admin/users", new() { ["Form.Email"] = email, ["Form.Name"] = "<b>Mallory</b>", ["Form.Role"] = "Operator", ["Form.Password"] = Platform.Password });
        Assert.Contains($"Added {email}.", added, StringComparison.Ordinal);
        Assert.Contains("&lt;b&gt;Mallory&lt;/b&gt;", added, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>Mallory", added, StringComparison.Ordinal);

        using var user = platform.Anonymous();
        async Task<Session?> SignInAsync()
        {
            var response = await user.PostAsJsonAsync("/api/v1/auth/token", new { email, password = Platform.Password }, Stop);
            return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<Session>(Stop) : null;
        }
        async Task<HttpStatusCode> UseAsync(Session session)
        {
            user.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);
            return (await user.GetAsync("/api/v1/zones", Stop)).StatusCode;
        }

        var asOperator = (await SignInAsync())!;
        Assert.Equal(("Operator", HttpStatusCode.OK), (asOperator.User.Role, await UseAsync(asOperator)));
        var userId = UserId().Matches(added).Select(match => match.Groups[1].Value).Single(id => added.Contains($"users/{id}/role", StringComparison.Ordinal)
            && added[..added.IndexOf($"users/{id}/role", StringComparison.Ordinal)].LastIndexOf(email, StringComparison.Ordinal) > added[..added.IndexOf($"users/{id}/role", StringComparison.Ordinal)].LastIndexOf("<tr>", StringComparison.Ordinal));

        Assert.Contains("is now Viewer", await SubmitAsync(admin, $"/admin/users/{userId}/role", new() { ["role"] = "Viewer" }), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Unauthorized, await UseAsync(asOperator));
        var asViewer = (await SignInAsync())!;
        Assert.Equal(("Viewer", HttpStatusCode.OK), (asViewer.User.Role, await UseAsync(asViewer)));

        await SubmitAsync(admin, $"/admin/users/{userId}/disabled", new() { ["disabled"] = "true" });
        Assert.Equal(HttpStatusCode.Unauthorized, await UseAsync(asViewer));
        Assert.Null(await SignInAsync());

        var audit = await admin.GetStringAsync("/admin/audit", Stop);
        foreach (var expected in new[] { "user-added", "is now Viewer", "can no longer sign in" }) Assert.Contains(expected, audit, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Explains_what_is_wrong_with_a_form()
    {
        using var admin = await BrowserAsync(Roles.Admin);
        var form = new Dictionary<string, string> { ["Form.Email"] = "nonsense", ["Form.Name"] = "", ["Form.Role"] = "Emperor", ["Form.Password"] = "short" };
        var page = await SubmitAsync(admin, "/admin/users", form, HttpStatusCode.UnprocessableEntity);
        foreach (var expected in new[] { "This is not an e-mail address.", "Enter a name.", "Use at least 12 characters." }) Assert.Contains(expected, page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Is_closed_to_everybody_else()
    {
        using var stranger = platform.Browser();
        Assert.Equal(HttpStatusCode.Redirect, (await stranger.GetAsync("/admin/users", Stop)).StatusCode);
        using var worker = await BrowserAsync(Roles.Operator);
        Assert.Equal(HttpStatusCode.Redirect, (await worker.GetAsync("/admin/users", Stop)).StatusCode);

        // A form on another website: the browser would send the cookie along, but cannot know the hidden token.
        using var admin = await BrowserAsync(Roles.Admin);
        using var forged = new FormUrlEncodedContent(new Dictionary<string, string> { ["disabled"] = "true" });
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync("/admin/users/1/disabled", forged, Stop)).StatusCode);
    }

    private async Task<HttpClient> BrowserAsync(string role)
    {
        var client = platform.Browser();
        var response = await client.PostAsJsonAsync("/api/v1/auth/token", new { email = $"{role}@{platform.North}.example".ToLowerInvariant(), password = Platform.Password }, Stop);
        var cookie = response.Headers.GetValues("Set-Cookie").Single();
        foreach (var protection in new[] { "secure", "httponly", "samesite=strict" }) Assert.Contains(protection, cookie, StringComparison.OrdinalIgnoreCase);
        return client;
    }

    private static async Task<string> SubmitAsync(HttpClient client, string path, Dictionary<string, string> fields, HttpStatusCode expected = HttpStatusCode.Redirect)
    {
        var page = await client.GetStringAsync("/admin/users", Stop);
        fields["__RequestVerificationToken"] = FormToken().Match(page).Groups[1].Value;
        using var content = new FormUrlEncodedContent(fields);
        var response = await client.PostAsync(path, content, Stop);
        Assert.Equal(expected, response.StatusCode);
        return expected == HttpStatusCode.Redirect ? await client.GetStringAsync("/admin/users", Stop) : await response.Content.ReadAsStringAsync(Stop);
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex FormToken();

    [GeneratedRegex("users/(\\d+)/role")]
    private static partial Regex UserId();
}

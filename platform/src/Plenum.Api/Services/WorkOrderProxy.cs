using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Plenum.Api.Security;
using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.Transforms;

namespace Plenum.Api.Services;

/// <summary>
/// Shows the legacy work-order portal under /workorders/, inside the platform's own sign-in. The old application knows
/// nothing about tokens: the proxy tells it who the user is in headers and signs them, and a module there checks the
/// signature. This way the portal can be replaced page by page without the users noticing.
/// </summary>
public static class WorkOrderProxy
{
    public const string Policy = "portal";
    private const string Prefix = "/workorders";

    public static void AddWorkOrderProxy(this IServiceCollection services, Uri legacy, string signingKey)
    {
        var key = Encoding.UTF8.GetBytes(signingKey);
        services.AddReverseProxy().LoadFromMemory(
            [new RouteConfig { RouteId = "work-orders", ClusterId = "legacy", AuthorizationPolicy = Policy, Match = new RouteMatch { Path = Prefix + "/{**rest}" } }],
            [new ClusterConfig { ClusterId = "legacy", Destinations = new Dictionary<string, DestinationConfig> { ["portal"] = new() { Address = legacy.ToString() } } }])
            .AddTransforms(context =>
            {
                context.AddPathRemovePrefix(Prefix);
                context.AddRequestTransform(request =>
                {
                    Sign(request, key);
                    return ValueTask.CompletedTask;
                });
            });
    }

    private static void Sign(RequestTransformContext context, byte[] key)
    {
        var user = context.HttpContext.User;
        var headers = context.ProxyRequest.Headers;
        foreach (var name in headers.Select(header => header.Key).Where(name => name.StartsWith("X-Plenum-", StringComparison.OrdinalIgnoreCase)).ToList())
            headers.Remove(name);  // Whatever the browser sent under these names is not ours.

        var cookies = context.HttpContext.Request.Cookies.Where(cookie => cookie.Key != Cookies.Name).Select(cookie => $"{cookie.Key}={cookie.Value}").ToList();
        headers.Remove("Cookie");
        if (cookies.Count > 0) headers.TryAddWithoutValidation("Cookie", string.Join("; ", cookies));

        var tenant = user.FindFirstValue(PlenumClaims.Tenant)!;
        var role = user.FindFirstValue(PlenumClaims.Role)!;
        var time = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var path = context.Path.ToUriComponent() + context.Query.QueryString;
        var text = $"{tenant}\n{user.EmailAddress()}\n{role}\n{time}\n{context.HttpContext.Request.Method}\n{path}";
        headers.Add("X-Plenum-Tenant", tenant);
        headers.Add("X-Plenum-User", user.EmailAddress());
        headers.Add("X-Plenum-Role", role);
        headers.Add("X-Plenum-Time", time);
        headers.Add("X-Plenum-Signature", Convert.ToBase64String(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(text))));
    }
}

public static class Cookies
{
    public const string Name = "plenum";
}

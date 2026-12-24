using System;
using System.Web;

namespace Plenum.WorkOrders;

/// <summary>
/// Browsers reach this site only through the platform's proxy. The proxy knows who is signed in and says so in
/// signed headers. This module checks the signature and turns the headers into the current user.
/// </summary>
public sealed class FacadeAuthModule : IHttpModule
{
    private const int MaxAgeSeconds = 60;

    public void Init(HttpApplication app) => app.AuthenticateRequest += (_, _) => Authenticate(app);

    public void Dispose() { }

    private static void Authenticate(HttpApplication app)
    {
        if (IsOpen(app.Request)) return;
        var user = ReadUser(app.Request);
        if (user != null)
        {
            app.Context.User = user;
            return;
        }
        app.Response.StatusCode = 401;
        app.Response.TrySkipIisCustomErrors = true;
        app.Response.ContentType = "text/plain";
        app.Response.Write("You are not signed in. Sign in to Plenum and open the work orders again.");
        app.CompleteRequest();
    }

    /// <summary>The style sheet is public, and SOAP calls carry their own key.</summary>
    private static bool IsOpen(HttpRequest request)
    {
        var path = request.AppRelativeCurrentExecutionFilePath;
        return path.StartsWith("~/Content/", StringComparison.OrdinalIgnoreCase)
            || path.Equals("~/WorkOrders.asmx", StringComparison.OrdinalIgnoreCase);
    }

    private static PlenumUser ReadUser(HttpRequest request)
    {
        string Header(string name) => request.Headers["X-Plenum-" + name] ?? "";

        var (tenant, name, role, time) = (Header("Tenant"), Header("User"), Header("Role"), Header("Time"));
        if (tenant == "" || name == "" || role == "" || !long.TryParse(time, out var sentAt)) return null;

        // Covers the whole address, so that a signature for one work order does not open another one.
        var expected = Keys.Sign(Settings.ProxyKey, $"{tenant}\n{name}\n{role}\n{time}\n{request.HttpMethod}\n{request.RawUrl}");
        if (!Keys.AreEqual(Header("Signature"), expected)) return null;

        var age = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - sentAt;
        return age is >= -MaxAgeSeconds and <= MaxAgeSeconds ? new PlenumUser(name, tenant, role) : null;
    }
}

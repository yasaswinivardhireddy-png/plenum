using System;
using System.Collections.Specialized;
using System.Web;
using System.Web.UI;

namespace Plenum.WorkOrders;

/// <summary>What all pages for signed-in people share.</summary>
public abstract class PortalPage : Page
{
    protected new PlenumUser User => (PlenumUser)base.User;

    protected WorkOrderStore Store => new(User.Tenant);

    protected static string Time(DateTime? utc) => utc?.ToString("d MMM yyyy, HH:mm 'UTC'");

    protected override void OnInit(EventArgs e)
    {
        // Ties each form to the person it was made for. A form from anybody else is refused, which stops CSRF.
        ViewStateUserKey = $"{User.Tenant}\n{User.Identity.Name}";
        Response.Cache.SetCacheability(HttpCacheability.NoCache);
        Response.Cache.SetNoStore();
        base.OnInit(e);
    }

    /// <summary>
    /// Web Forms would also accept a form in the query string of a GET request. Then a link could change data, so only
    /// a POST counts.
    /// </summary>
    protected override NameValueCollection DeterminePostBackMode() =>
        Request.HttpMethod == "POST" ? base.DeterminePostBackMode() : null;

    /// <summary>
    /// Ends a form post with a redirect. Response.Redirect cannot do this here: it writes "/WorkOrder.aspx", and for
    /// the browser that is outside of /workorders/. A relative address stays inside.
    /// </summary>
    protected void SeeOther(string relativeUrl)
    {
        Response.StatusCode = 303;
        Response.RedirectLocation = relativeUrl;
        Response.SuppressContent = true;
        Context.ApplicationInstance.CompleteRequest();
    }
}

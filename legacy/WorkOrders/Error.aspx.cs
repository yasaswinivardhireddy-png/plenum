using System;
using System.Web;
using System.Web.UI;

namespace Plenum.WorkOrders;

/// <summary>Says what happened and what to do next. The technical details are in the Windows event log only.</summary>
public partial class ErrorPage : Page
{
    protected string Message { get; private set; }

    protected void Page_Load(object sender, EventArgs e)
    {
        // Without an error, IIS found no file for the address, or somebody opened this page itself.
        var error = Server.GetLastError() ?? new HttpException(404, "");
        var status = (error as HttpException)?.GetHttpCode() ?? 500;
        (Response.StatusCode, Title, Message) = error.GetBaseException() switch
        {
            HttpRequestValidationException => (400, "This text is not allowed",
                "It looks like HTML. Go back, remove characters such as < or &# and try again."),
            ViewStateException => (400, "This form is no longer valid",
                "It is too old, or somebody else opened it. Open the work order again and repeat your change."),
            _ when status == 403 => (403, "You cannot change work orders",
                "Your role can only read them. Ask an operator to make the change."),
            _ when status == 404 => (404, "We could not find that",
                "There is no such page or work order. Check the number, or pick a work order from the list."),
            _ => (status, "Something went wrong", "The problem is on our side. Try again in a few minutes.")
        };
        Response.TrySkipIisCustomErrors = true;
    }
}

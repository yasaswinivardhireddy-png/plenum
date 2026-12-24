using System;
using System.Linq;
using System.Web;
using System.Web.UI.WebControls;

namespace Plenum.WorkOrders;

public partial class WorkOrderPage : PortalPage
{
    protected WorkOrder Order { get; private set; }

    protected string SavedMessage => Request.QueryString["saved"] switch
    {
        "assigned" when Order.Status == "Assigned" => $"The work order is assigned to {Order.AssignedTo}.",
        "closed" when Order.Status == "Closed" => "The work order is closed.",
        _ => ""
    };

    /// <summary>
    /// The version of the order that the page shows. View state is signed and encrypted, so it comes back unchanged.
    /// </summary>
    private byte[] ShownVersion
    {
        get => (byte[])ViewState["Version"];
        set => ViewState["Version"] = value;
    }

    protected void Page_Init(object sender, EventArgs e)
    {
        // The buttons are hidden for viewers, but a request can be made by hand.
        if (Request.HttpMethod == "POST" && !User.CanEdit) throw new HttpException(403, "This role can only read.");

        int.TryParse(Request.QueryString["number"], out var number);
        ReadOrder(number);
        if (!IsPostBack) Assignee.Text = Order.AssignedTo;
    }

    protected void Assign_Click(object sender, EventArgs e)
    {
        Validate("Assign");
        if (IsValid) Finish(Store.Assign(Order.Number, ShownVersion, Clean(Assignee.Text)), "assigned");
    }

    protected void Close_Click(object sender, EventArgs e)
    {
        Validate("Close");
        if (IsValid) Finish(Store.Close(Order.Number, ShownVersion, Clean(Resolution.Text)), "closed");
    }

    protected void Page_PreRender(object sender, EventArgs e)
    {
        Title = $"Work order {Order.Number}";
        ShownVersion = Order.Version;
        Saved.Visible = !IsPostBack && SavedMessage != "";
        var isClosed = Order.Status == "Closed";
        ClosedDetails.Visible = isClosed;
        Actions.Visible = !isClosed && User.CanEdit;
        ReadOnlyNote.Visible = !isClosed && !User.CanEdit;

        foreach (BaseValidator validator in Validators)
        {
            if (validator.IsValid) continue;
            var box = (TextBox)validator.FindControl(validator.ControlToValidate);
            box.CssClass += " is-invalid";
            box.Attributes["aria-invalid"] = "true";
            box.Attributes["aria-describedby"] = validator.ClientID;
            box.Attributes["autofocus"] = "autofocus";
        }
    }

    private void ReadOrder(int number) => Order = Store.Get(number) ?? throw new HttpException(404, "No such work order.");

    private void Finish(bool isSaved, string message)
    {
        if (isSaved)
        {
            SeeOther($"WorkOrder.aspx?number={Order.Number}&saved={message}");
            return;
        }
        ReadOrder(Order.Number);
        Conflict.Visible = true;
    }

    // Browsers send a line break as two characters but count it as one, so \r goes. The other control characters go
    // too: XML cannot carry them, and the SOAP answer would be broken.
    private static string Clean(string text) =>
        new string(text.Where(c => c is '\n' or '\t' || !char.IsControl(c)).ToArray()).Trim();
}

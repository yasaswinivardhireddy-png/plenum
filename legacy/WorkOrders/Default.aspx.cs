using System;
using System.Linq;
using System.Web;
using System.Web.UI.WebControls;

namespace Plenum.WorkOrders;

/// <summary>
/// The list. Its whole state is in the address, so links can be shared and the Back button works. Paging and sorting
/// happen in the database: the grid only gets the rows of one page.
/// </summary>
public partial class DefaultPage : PortalPage
{
    private const int PageSize = 20;
    private static readonly string[] SortColumns = { "Number", "Title", "Site", "Priority", "Status", "AssignedTo", "CreatedAt" };

    private string sort;
    private bool descending;

    protected bool IsFiltered => Status.SelectedValue != "" || Search.Text != "";

    protected void Page_Load(object sender, EventArgs e)
    {
        sort = SortColumns.Contains(Request.QueryString["sort"]) ? Request.QueryString["sort"] : "Number";
        descending = Request.QueryString["dir"] != "asc";
        if (!IsPostBack) ShowPage();
    }

    protected void Filter_Click(object sender, EventArgs e) => SeeOther(ListUrl(sort, descending, 1));

    private void ShowPage()
    {
        Status.SelectedValue = Status.Items.FindByValue(Request.QueryString["status"])?.Value ?? "";
        Search.Text = Request.QueryString["q"]?.Trim();
        int.TryParse(Request.QueryString["page"], out var page);
        page = Math.Max(page, 1);

        var orders = Store.List(Status.SelectedValue, Search.Text, sort, descending, page, PageSize, out var total);
        if (orders.Count == 0 && page > 1)
        {
            SeeOther(ListUrl(sort, descending, 1));
            return;
        }
        Orders.DataSource = orders;
        Orders.DataBind();

        var pages = (total + PageSize - 1) / PageSize;
        Pager.Visible = total > 0;
        PageInfo.Text = $"Page {page} of {pages}, {total} work order{(total == 1 ? "" : "s")}";
        PreviousLink.Visible = page > 1;
        PreviousLink.NavigateUrl = ListUrl(sort, descending, page - 1);
        NextLink.Visible = page < pages;
        NextLink.NavigateUrl = ListUrl(sort, descending, page + 1);
    }

    /// <summary>Turns the column titles into links that sort. A second click turns the order around.</summary>
    protected void Orders_RowCreated(object sender, GridViewRowEventArgs e)
    {
        if (e.Row.RowType != DataControlRowType.Header) return;
        e.Row.TableSection = TableRowSection.TableHeader;
        foreach (DataControlFieldCell cell in e.Row.Cells)
        {
            var column = cell.ContainingField.SortExpression;
            if (column == "") continue;
            var isCurrent = column == sort;
            if (isCurrent) cell.Attributes["aria-sort"] = descending ? "descending" : "ascending";
            cell.Controls.Add(new HyperLink
            {
                Text = cell.ContainingField.HeaderText,
                NavigateUrl = ListUrl(column, isCurrent && !descending, 1)
            });
        }
    }

    private string ListUrl(string sortColumn, bool isDescending, int page)
    {
        var query = HttpUtility.ParseQueryString("");
        query["status"] = Status.SelectedValue;
        query["q"] = Search.Text.Trim();
        query["sort"] = sortColumn;
        query["dir"] = isDescending ? "desc" : "asc";
        query["page"] = page.ToString();
        return "Default.aspx?" + query;
    }
}

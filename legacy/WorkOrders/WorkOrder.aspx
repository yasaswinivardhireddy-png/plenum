<%@ Page Language="C#" MasterPageFile="~/Site.master" AutoEventWireup="true" CodeBehind="WorkOrder.aspx.cs" Inherits="Plenum.WorkOrders.WorkOrderPage" %>
<asp:Content ContentPlaceHolderID="Main" runat="server">
  <p><asp:HyperLink runat="server" NavigateUrl="~/Default.aspx" Text="Back to all work orders" /></p>

  <asp:Panel ID="Conflict" runat="server" Visible="false" CssClass="alert alert-warning" role="alert">
    Somebody else changed this work order while you had it open, so your change was not saved.
    The page now shows the latest details. Check them and try again if it is still needed.
  </asp:Panel>
  <asp:Panel ID="Saved" runat="server" Visible="false" CssClass="alert alert-success" role="status">
    <%: SavedMessage %>
  </asp:Panel>

  <h1 class="h3 text-break"><%: Order.Title %></h1>
  <p>Work order <%: Order.Number %> <span class="state state--<%: Order.StatusClass %> ms-2"><%: Order.Status %></span></p>

  <div class="row g-3">
    <div class="col-lg-7">
      <section class="panel" aria-labelledby="details">
        <h2 id="details" class="h5">Details</h2>
        <dl class="row mb-0">
          <dt class="col-sm-4">Site</dt>
          <dd class="col-sm-8"><%: Order.Site %></dd>
          <dt class="col-sm-4">Location</dt>
          <dd class="col-sm-8"><%: Order.Location %></dd>
          <dt class="col-sm-4">Priority</dt>
          <dd class="col-sm-8"><%: Order.PriorityName %></dd>
          <dt class="col-sm-4">Description</dt>
          <dd class="col-sm-8 multiline"><%: Order.Description == "" ? "No description" : Order.Description %></dd>
          <dt class="col-sm-4">Assigned to</dt>
          <dd class="col-sm-8"><%: Order.AssignedTo == "" ? "Nobody yet" : Order.AssignedTo %></dd>
          <dt class="col-sm-4">Created</dt>
          <dd class="col-sm-8"><%: Time(Order.CreatedAt) %></dd>
          <dt class="col-sm-4">Last change</dt>
          <dd class="col-sm-8"><%: Time(Order.UpdatedAt) %></dd>
          <asp:PlaceHolder ID="ClosedDetails" runat="server">
            <dt class="col-sm-4">Closed</dt>
            <dd class="col-sm-8"><%: Time(Order.ClosedAt) %></dd>
            <dt class="col-sm-4">What was done</dt>
            <dd class="col-sm-8 multiline"><%: Order.Resolution %></dd>
          </asp:PlaceHolder>
        </dl>
      </section>
    </div>

    <%-- The browser checks the "required" attribute, and the validators check again on the server. Web Forms could do
         the first part too, but only with inline script, and the content security policy forbids that. So the validators
         have no client script, and the click handlers start the validation instead of the buttons. --%>
    <asp:Panel ID="Actions" runat="server" CssClass="col-lg-5">
      <section class="panel mb-3" aria-labelledby="assign">
        <h2 id="assign" class="h5">Assign</h2>
        <div class="mb-3">
          <asp:Label runat="server" AssociatedControlID="Assignee" CssClass="form-label" Text="Who does the work?" />
          <asp:TextBox ID="Assignee" runat="server" CssClass="form-control" MaxLength="100" autocomplete="off" />
          <asp:RequiredFieldValidator ID="AssigneeRequired" runat="server" ControlToValidate="Assignee" ValidationGroup="Assign"
            EnableClientScript="false" Display="Dynamic" CssClass="d-block text-danger small mt-1" Text="Enter a name." />
        </div>
        <asp:Button ID="AssignButton" runat="server" CausesValidation="false" OnClick="Assign_Click" formnovalidate="formnovalidate"
          CssClass="btn btn-outline-primary" Text="Assign" />
      </section>

      <section class="panel" aria-labelledby="close">
        <h2 id="close" class="h5">Close</h2>
        <div class="mb-3">
          <asp:Label runat="server" AssociatedControlID="Resolution" CssClass="form-label" Text="What was done?" />
          <asp:TextBox ID="Resolution" runat="server" TextMode="MultiLine" Rows="5" CssClass="form-control" MaxLength="2000" required="required" />
          <asp:RequiredFieldValidator ID="ResolutionRequired" runat="server" ControlToValidate="Resolution" ValidationGroup="Close"
            EnableClientScript="false" Display="Dynamic" CssClass="d-block text-danger small mt-1"
            Text="Describe what was done, then close the work order." />
        </div>
        <asp:Button ID="CloseButton" runat="server" CausesValidation="false" OnClick="Close_Click" CssClass="btn btn-primary" Text="Close work order" />
      </section>
    </asp:Panel>

    <asp:Panel ID="ReadOnlyNote" runat="server" CssClass="col-lg-5">
      <p class="panel mb-0">Your role can only read work orders. Ask an operator to assign or close this one.</p>
    </asp:Panel>
  </div>
</asp:Content>

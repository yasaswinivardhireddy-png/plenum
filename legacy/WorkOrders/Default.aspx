<%@ Page Title="Work orders" Language="C#" MasterPageFile="~/Site.master" AutoEventWireup="true" CodeBehind="Default.aspx.cs" Inherits="Plenum.WorkOrders.DefaultPage" %>
<asp:Content ContentPlaceHolderID="Main" runat="server">
  <h1 class="h3 mb-3">Work orders</h1>

  <div class="panel mb-3" role="search">
    <div class="row g-3 align-items-end">
      <div class="col-sm-3 col-lg-2">
        <asp:Label runat="server" AssociatedControlID="Status" CssClass="form-label" Text="Status" />
        <asp:DropDownList ID="Status" runat="server" CssClass="form-select">
          <asp:ListItem Value="" Text="All" />
          <asp:ListItem Value="Open" />
          <asp:ListItem Value="Assigned" />
          <asp:ListItem Value="Closed" />
        </asp:DropDownList>
      </div>
      <div class="col-sm">
        <asp:Label runat="server" AssociatedControlID="Search" CssClass="form-label" Text="Number, title, place or person" />
        <asp:TextBox ID="Search" runat="server" CssClass="form-control" MaxLength="100" />
      </div>
      <div class="col-auto">
        <asp:Button ID="FilterButton" runat="server" CssClass="btn btn-primary" OnClick="Filter_Click" Text="Search" />
      </div>
    </div>
  </div>

  <div class="panel">
    <div class="table-responsive">
      <asp:GridView ID="Orders" runat="server" ItemType="Plenum.WorkOrders.WorkOrder" AutoGenerateColumns="false"
        CssClass="table table-hover align-middle mb-0" GridLines="None" CellSpacing="-1" OnRowCreated="Orders_RowCreated">
        <HeaderStyle CssClass="text-nowrap" />
        <Columns>
          <asp:BoundField HeaderText="Number" DataField="Number" SortExpression="Number" ItemStyle-CssClass="numeric" />
          <asp:TemplateField HeaderText="Title" SortExpression="Title" ItemStyle-CssClass="wide-text">
            <ItemTemplate><a href="WorkOrder.aspx?number=<%#: Item.Number %>"><%#: Item.Title %></a></ItemTemplate>
          </asp:TemplateField>
          <asp:TemplateField HeaderText="Place" SortExpression="Site" ItemStyle-CssClass="wide-text">
            <ItemTemplate><%#: Item.Site %><div class="small text-body-secondary"><%#: Item.Location %></div></ItemTemplate>
          </asp:TemplateField>
          <asp:BoundField HeaderText="Priority" DataField="PriorityName" SortExpression="Priority" />
          <asp:TemplateField HeaderText="Status" SortExpression="Status">
            <ItemTemplate><span class="state state--<%#: Item.StatusClass %>"><%#: Item.Status %></span></ItemTemplate>
          </asp:TemplateField>
          <asp:BoundField HeaderText="Assigned to" DataField="AssignedTo" SortExpression="AssignedTo" />
          <asp:TemplateField HeaderText="Created" SortExpression="CreatedAt" ItemStyle-CssClass="text-nowrap">
            <ItemTemplate><%#: Time(Item.CreatedAt) %></ItemTemplate>
          </asp:TemplateField>
        </Columns>
        <EmptyDataTemplate>
          <p class="fw-semibold mb-1"><%#: IsFiltered ? "No work order matches your search." : "There are no work orders yet." %></p>
          <p class="mb-0"><%#: IsFiltered ? "Try another word, or choose the status All." : "Plenum creates one when somebody orders work for an alarm." %></p>
        </EmptyDataTemplate>
      </asp:GridView>
    </div>

    <nav id="Pager" runat="server" class="d-flex flex-wrap align-items-center gap-3 mt-3" aria-label="Pages">
      <asp:HyperLink ID="PreviousLink" runat="server" CssClass="btn btn-outline-primary btn-sm" Text="Previous" />
      <span><asp:Literal ID="PageInfo" runat="server" Mode="Encode" /></span>
      <asp:HyperLink ID="NextLink" runat="server" CssClass="btn btn-outline-primary btn-sm" Text="Next" />
    </nav>
  </div>
</asp:Content>

<%@ Page Language="C#" AutoEventWireup="true" CodeBehind="Error.aspx.cs" Inherits="Plenum.WorkOrders.ErrorPage" EnableViewState="false" %>
<!DOCTYPE html>
<html lang="en">
<head runat="server">
  <title></title>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <link href="~/Content/plenum.css" rel="stylesheet" runat="server" />
</head>
<body>
  <main class="container py-5">
    <div class="panel">
      <h1 class="h3"><%: Title %></h1>
      <p><%: Message %></p>
      <asp:HyperLink runat="server" NavigateUrl="~/Default.aspx" CssClass="btn btn-primary" Text="Show all work orders" />
    </div>
  </main>
</body>
</html>

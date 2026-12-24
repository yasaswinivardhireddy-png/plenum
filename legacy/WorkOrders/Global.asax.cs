using System;
using System.Web;

namespace Plenum.WorkOrders;

public class Global : HttpApplication
{
    protected void Application_Start(object sender, EventArgs e) => Settings.Load();
}

using System;
using System.Configuration;

namespace Plenum.WorkOrders;

/// <summary>An environment variable wins over the entry with the same name in Web.config.</summary>
public static class Settings
{
    public static string ConnectionString { get; private set; }
    public static string ServiceKey { get; private set; }
    public static string ProxyKey { get; private set; }

    /// <summary>Runs at start-up, so a missing key stops the site at once.</summary>
    public static void Load()
    {
        ConnectionString = Read("PLENUM_WORKORDERS_SQL");
        ServiceKey = Read("PLENUM_WORKORDERS_SERVICE_KEY");
        ProxyKey = Read("PLENUM_WORKORDERS_PROXY_KEY");
    }

    private static string Read(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(value)) value = ConfigurationManager.AppSettings[name];
        if (string.IsNullOrWhiteSpace(value))
            throw new ConfigurationErrorsException($"{name} is empty. Set it as an environment variable or in Web.config.");
        return value;
    }
}

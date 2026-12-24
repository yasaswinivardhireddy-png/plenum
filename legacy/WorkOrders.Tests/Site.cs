using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Plenum.WorkOrders.Tests;

[assembly: AssemblyFixture(typeof(Site))]

namespace Plenum.WorkOrders.Tests;

/// <summary>The built site under IIS Express with its own database. All tests share it, each with its own tenants.</summary>
public sealed class Site : IAsyncLifetime
{
    public const string ServiceKey = "service-key-for-tests";
    public const string ProxyKey = "proxy-key-for-tests";

    private static readonly string SiteFolder = Path.GetFullPath(@"..\..\..\..\WorkOrders", AppContext.BaseDirectory);

    private readonly string database = "PlenumLegacyTests_" + Guid.NewGuid().ToString("N");
    private IisExpress? server;

    public HttpClient Http => server!.Http;

    public async ValueTask InitializeAsync()
    {
        await RunSql($"CREATE DATABASE {database}", "master");
        var script = await File.ReadAllTextAsync(Path.Combine(SiteFolder, @"..\Database.sql"));
        for (var run = 1; run <= 2; run++) // the script must survive a second run
        {
            foreach (var batch in Regex.Split(script, @"^GO\s*$", RegexOptions.Multiline).Where(batch => batch.Trim() != ""))
                await RunSql(batch);
        }
        server = await IisExpress.Start(SiteFolder, ConnectionString(database), ServiceKey, ProxyKey);
    }

    /// <summary>Another copy of the site, to see what it does when it is set up wrong.</summary>
    public Task<IisExpress> StartAnother(string serviceKey = ServiceKey, string proxyKey = ProxyKey, string? database = null) =>
        IisExpress.Start(SiteFolder, ConnectionString(database ?? this.database), serviceKey, proxyKey);

    public async ValueTask DisposeAsync()
    {
        server?.Dispose();
        SqlConnection.ClearAllPools();
        await RunSql($"ALTER DATABASE {database} SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE {database}", "master");
    }

    /// <summary>Runs SQL directly, to check what the site has really stored.</summary>
    public async Task<object?> RunSql(string sql, string? inDatabase = null)
    {
        await using var connection = new SqlConnection(ConnectionString(inDatabase ?? database));
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        return await command.ExecuteScalarAsync();
    }

    private static string ConnectionString(string name)
    {
        var server = Environment.GetEnvironmentVariable("PLENUM_LEGACY_SQL");
        if (string.IsNullOrEmpty(server)) server = @"Server=(localdb)\plenumlegacy;Integrated Security=true";
        return $"{server};Database={name}";
    }
}

/// <summary>One IIS Express process with a configuration of its own, so nothing depends on the user's settings.</summary>
public sealed class IisExpress : IDisposable
{
    private static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "IIS Express");

    private readonly Process process;
    private readonly string home;

    public HttpClient Http { get; }

    private IisExpress(Process process, string home, int port)
    {
        this.process = process;
        this.home = home;
        Http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri($"http://localhost:{port}/")
        };
    }

    public static async Task<IisExpress> Start(string siteFolder, string connectionString, string serviceKey, string proxyKey)
    {
        if (!File.Exists(Path.Combine(siteFolder, @"bin\Plenum.WorkOrders.dll")))
            throw new InvalidOperationException("Build WorkOrders.csproj with MSBuild first. The README has the command.");

        var port = FreePort();
        var home = Path.Combine(AppContext.BaseDirectory, $"iis-{port}");
        Directory.CreateDirectory(Path.Combine(home, "config"));
        foreach (var file in Directory.GetFiles(Path.Combine(Folder, @"config\templates\PersonalWebServer")))
        {
            var text = (await File.ReadAllTextAsync(file))
                .Replace(@"%IIS_SITES_HOME%\WebSite1", siteFolder)
                .Replace(":8080:localhost", $":{port}:localhost");
            await File.WriteAllTextAsync(Path.Combine(home, "config", Path.GetFileName(file)), text);
        }

        var start = new ProcessStartInfo(Path.Combine(Folder, "iisexpress.exe"))
        {
            ArgumentList = { $@"/config:{home}\config\applicationhost.config", $"/userhome:{home}", "/systray:false" },
            Environment =
            {
                ["PLENUM_WORKORDERS_SQL"] = connectionString,
                ["PLENUM_WORKORDERS_SERVICE_KEY"] = serviceKey,
                ["PLENUM_WORKORDERS_PROXY_KEY"] = proxyKey,
                ["TEMP"] = home,
                ["TMP"] = home
            }
        };
        var server = new IisExpress(Process.Start(start)!, home, port);
        try
        {
            await server.WaitUntilItAnswers();
            return server;
        }
        catch
        {
            server.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        Http.Dispose();
        process.Kill(entireProcessTree: true);
        process.WaitForExit();
        process.Dispose();
        Directory.Delete(home, recursive: true);
    }

    private async Task WaitUntilItAnswers()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var response = await Http.GetAsync("Content/workorders.css");
                return;
            }
            catch (HttpRequestException) when (attempt < 60 && !process.HasExited)
            {
                await Task.Delay(500);
            }
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}

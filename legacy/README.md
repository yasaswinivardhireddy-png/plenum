# Work orders (legacy)

The work-order system that a facility team already had before Plenum: ASP.NET Web Forms on .NET Framework 4.8, a SOAP
service (ASMX) and SQL Server with stored procedures. Plenum does not replace it. It creates work orders over SOAP and
shows the pages through its own proxy.

## Run it

You need Windows, Visual Studio 2026 with the ASP.NET workload, SQL Server LocalDB, `sqlcmd` and, for the tests, the
.NET 10 SDK. Build the theme first (`npm run build` in `../styles`), then open a Developer PowerShell in this folder:

```powershell
msbuild WorkOrders\WorkOrders.csproj -p:Configuration=Release

SqlLocalDB create plenumlegacy 17.0                       # once
SqlLocalDB start plenumlegacy
$server = (SqlLocalDB info plenumlegacy | Select-String 'np:.*').Matches.Value
sqlcmd -S $server -Q "CREATE DATABASE PlenumWorkOrders"   # once
sqlcmd -S $server -d PlenumWorkOrders -i Database.sql

$env:PLENUM_WORKORDERS_SERVICE_KEY = '<the SOAP key>'
$env:PLENUM_WORKORDERS_PROXY_KEY = '<the key that the proxy signs with>'
& "$env:ProgramFiles\IIS Express\iisexpress.exe" /path:$PWD\WorkOrders /port:5081
```

`PLENUM_WORKORDERS_SQL` sets another connection string. All three settings can also be in `Web.config`. The site does
not start while a key is empty; the reason is in the Windows event log, like all other errors.

Tests: `dotnet test WorkOrders.Tests`. They start the built site under IIS Express with a database of their own and
remove both afterwards. `PLENUM_LEGACY_SQL` points them to another SQL Server.

## How the platform talks to it

**SOAP**: `POST /WorkOrders.asmx`, SOAP 1.1, action `urn:plenum:workorders:v1/Create`, `/Get` or `/FindByLocation`, with
the header `ServiceKey { Key, Tenant }`. `Create` is safe to repeat: the same external id always gives the same number.
Fault codes: `Client.Authentication` (wrong key), `Client` (invalid input or unknown number), `Server` (try again later).

**Browser**: the proxy maps `/workorders/` to `/` and signs who is asking in the `X-Plenum-*` headers. Without a valid
signature from the last 60 seconds, the answer is 401. All links are relative, so the proxy must send `/workorders` to
`/workorders/`. Operators and admins can assign and close work orders. Everybody else can only read.

The pages use no JavaScript: the list works with links, the forms with plain buttons. That is why the content security
policy can forbid scripts completely. To run more than one server, set the same `machineKey` on all of them.

using System.Threading.RateLimiting;
using Azure.Data.Tables;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Azure.Devices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Driver;
using Plenum.Api;
using Plenum.Api.Live;
using Plenum.Api.Security;
using Plenum.Api.Services;
using Plenum.Data;

var builder = WebApplication.CreateBuilder(args);
var configuration = builder.Configuration;
if (args is ["migrate"])
{
    await Setup.MigrateAsync(configuration);
    return;
}
if (args is ["onboard", var file])
{
    await Setup.OnboardAsync(configuration, file);
    return;
}

static AccountCheck CheckOf(HttpContext http) => http.RequestServices.GetRequiredService<AccountCheck>();
string Connection(string name) => configuration.GetConnectionString(name) ?? throw new InvalidOperationException($"ConnectionStrings:{name} is missing.");
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.AddServerHeader = false;
    kestrel.Limits.MaxRequestBodySize = 1024 * 1024;
});

// Data. Connection strings are read when they are first used, so that tests can replace them.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<RequestTenant>();
builder.Services.AddScoped<ITenant>(services => services.GetRequiredService<RequestTenant>());
builder.Services.AddScoped<TenantConnectionInterceptor>();
builder.Services.AddDbContext<PlenumDb>((services, options) => options
    .UseSqlServer(Connection("Sql"), sql => sql.UseQuerySplittingBehavior(QuerySplittingBehavior.SingleQuery))
    .AddInterceptors(services.GetRequiredService<TenantConnectionInterceptor>()));
builder.Services.AddSingleton(_ => new StateStore(new MongoClient(Connection("Mongo")).GetDatabase("plenum")));
builder.Services.AddSingleton(_ => new TelemetryStore(new TableServiceClient(Connection("Storage"))));

// Use cases
builder.Services.AddOptions<LiveOptions>().BindConfiguration("Live");
builder.Services.AddScoped<Accounts>();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<AccountCheck>();
builder.Services.AddScoped<ZoneReader>();
builder.Services.AddScoped<SetpointService>();
builder.Services.AddScoped<AlarmService>();
builder.Services.AddSingleton<IDeviceCommands>(_ => new IotHubCommands(ServiceClient.CreateFromConnectionString(Connection("IotHub"))));
builder.Services.AddSingleton<Audience>();
builder.Services.AddHostedService<LivePublisher>();
if (configuration["WorkOrders:Address"] is { Length: > 0 } address)
{
    var legacy = new Uri(address);
    builder.Services.AddSingleton(SoapWorkOrders.Channels(legacy));
    builder.Services.AddScoped<IWorkOrders>(services => ActivatorUtilities.CreateInstance<SoapWorkOrders>(services, configuration["WorkOrders:ServiceKey"]!));
    builder.Services.AddWorkOrderProxy(legacy, configuration["WorkOrders:SigningKey"]!);
}
else
{
    builder.Services.AddSingleton<IWorkOrders, NoWorkOrders>();
}

// Web
builder.Services.AddControllersWithViews();
builder.Services.AddSignalR();
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ProblemExceptionHandler>();
builder.Services.AddHealthChecks().AddAsyncCheck("sql", async stop =>
{
    await using var connection = new Microsoft.Data.SqlClient.SqlConnection(Connection("Sql"));
    await connection.OpenAsync(stop);
    return HealthCheckResult.Healthy();
});
if (configuration["DataProtection:Path"] is { Length: > 0 } keys)
    builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(keys));

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = Accounts.Issuer,
            ValidAudience = Accounts.Issuer,
            IssuerSigningKeyResolver = (_, _, _, _) => [Accounts.SigningKey(configuration)],
            NameClaimType = PlenumClaims.Name,
            RoleClaimType = PlenumClaims.Role,
            ClockSkew = TimeSpan.FromSeconds(30),
        };
        // Browsers cannot send headers with a web socket, so SignalR puts the token into the query string.
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                if (context.HttpContext.Request.Path.StartsWithSegments("/hubs")) context.Token = context.Request.Query["access_token"];
                return Task.CompletedTask;
            },
            OnTokenValidated = async context =>
            {
                if (!await CheckOf(context.HttpContext).IsCurrentAsync(context.Principal!, context.HttpContext.RequestAborted)) context.Fail("The account has changed.");
            },
        };
    })
    .AddCookie(options =>
    {
        options.Cookie.Name = Cookies.Name;
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.LoginPath = "/";
        options.AccessDeniedPath = "/";
        options.SlidingExpiration = false;
        options.Events.OnValidatePrincipal = async context =>
        {
            if (!await CheckOf(context.HttpContext).IsCurrentAsync(context.Principal!, context.HttpContext.RequestAborted)) context.RejectPrincipal();
        };
    });
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme).RequireAuthenticatedUser().Build())
    .AddPolicy(WorkOrderProxy.Policy, policy => policy.AddAuthenticationSchemes(CookieAuthenticationDefaults.AuthenticationScheme).RequireAuthenticatedUser());

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(RateLimits.SignIn, http => RateLimitPartition.GetFixedWindowLimiter(http.Connection.RemoteIpAddress?.ToString() ?? "",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = configuration.GetValue("RateLimits:SignInsPerMinute", 10), Window = TimeSpan.FromMinutes(1) }));
    // One tenant cannot take the capacity of the others.
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http => http.User.FindFirst(PlenumClaims.Tenant)?.Value is { } tenant
        ? RateLimitPartition.GetTokenBucketLimiter(tenant, _ => new TokenBucketRateLimiterOptions
        {
            TokenLimit = configuration.GetValue("RateLimits:RequestsPerSecond", 200) * 2,
            TokensPerPeriod = configuration.GetValue("RateLimits:RequestsPerSecond", 200),
            ReplenishmentPeriod = TimeSpan.FromSeconds(1),
        })
        : RateLimitPartition.GetNoLimiter(""));
});

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.Use((context, next) =>
{
    if (!context.Request.Path.StartsWithSegments("/workorders"))  // The portal sends its own.
    {
        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data:; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "same-origin";
        if (context.Request.IsHttps) headers.StrictTransportSecurity = "max-age=31536000";
    }
    return next();
});
app.Use((context, next) =>
{
    // The links of the portal are relative, so its address has to end with a slash.
    if (context.Request.Path != "/workorders") return next();
    context.Response.Redirect("/workorders/");
    return Task.CompletedTask;
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapHealthChecks("/healthz", new() { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/readyz").AllowAnonymous();
if (app.Environment.IsDevelopment()) app.MapOpenApi().AllowAnonymous();
app.MapControllers();
app.MapHub<LiveHub>("/hubs/live", options => options.CloseOnAuthenticationExpiration = true);
if (configuration["WorkOrders:Address"] is { Length: > 0 }) app.MapReverseProxy();
app.Map("/api/{**rest}", () => Results.Problem(statusCode: StatusCodes.Status404NotFound));
app.MapFallbackToFile("/console/{**path:nonfile}", "console/index.html").AllowAnonymous();
app.MapFallbackToFile("index.html").AllowAnonymous();
await app.RunAsync();

namespace Plenum.Api
{
    public static class RateLimits
    {
        public const string SignIn = "sign-in";
    }
}

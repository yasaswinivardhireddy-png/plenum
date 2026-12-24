using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Plenum.Api.Security;
using Plenum.Data;

namespace Plenum.Api;

/// <summary>Commands for the operators of the platform: "migrate" and "onboard file.json". They need a database owner.</summary>
public static class Setup
{
    public sealed record Customer(string TenantId, string Name, IReadOnlyList<CustomerSite> Sites, IReadOnlyList<CustomerUser> Users);
    public sealed record CustomerSite(string Name, string City, string GatewayId, IReadOnlyList<CustomerZone> Zones);
    public sealed record CustomerZone(long Controller, string Name, string Floor);
    public sealed record CustomerUser(string Email, string Name, string Role);

    public static async Task MigrateAsync(IConfiguration configuration)
    {
        var admin = Admin(configuration);
        await Sql.MigrateAsync(admin);

        // The services sign in as a user that may work with the data but not change the rules.
        if (configuration["ServiceLogin:Name"] is not { Length: > 0 } name) return;
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(admin);
        await connection.OpenAsync();
        await using var command = Sql.Command(connection, """
            DECLARE @sql nvarchar(max) = N'';
            IF SUSER_ID(@name) IS NULL SET @sql += N'CREATE LOGIN ' + QUOTENAME(@name) + N' WITH PASSWORD = ' + QUOTENAME(@password, '''') + N';';
            IF USER_ID(@name) IS NULL SET @sql += N'CREATE USER ' + QUOTENAME(@name) + N' FOR LOGIN ' + QUOTENAME(@name) + N';';
            SET @sql += N'ALTER ROLE plenum_service ADD MEMBER ' + QUOTENAME(@name) + N';';
            EXEC (@sql);
            """, ("@name", name), ("@password", configuration["ServiceLogin:Password"]!));
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Adds customers with their sites, gateways, zones and users. Running it again adds only what is missing.</summary>
    public static async Task OnboardAsync(IConfiguration configuration, string file)
    {
        var admin = Admin(configuration);
        var password = configuration["InitialPassword"] ?? throw new InvalidOperationException("Set InitialPassword for the new users.");
        await using var stream = File.OpenRead(file);
        foreach (var customer in (await JsonSerializer.DeserializeAsync<IReadOnlyList<Customer>>(stream, JsonSerializerOptions.Web))!)
            await OnboardAsync(admin, customer, password);
    }

    public static async Task OnboardAsync(string connectionString, Customer customer, string password)
    {
        await using (var connection = await Sql.OpenAsync(connectionString, customer.TenantId, CancellationToken.None))
        {
            foreach (var site in customer.Sites)
            {
                await using var command = Sql.Command(connection, "EXEC dbo.OnboardTenant @tenant, @name, @site, @city, @gateway;",
                    ("@tenant", customer.TenantId), ("@name", customer.Name), ("@site", site.Name), ("@city", site.City), ("@gateway", site.GatewayId));
                await command.ExecuteNonQueryAsync();
            }
        }

        var tenant = new FixedTenant(customer.TenantId);
        await using var db = new PlenumDb(new DbContextOptionsBuilder<PlenumDb>().UseSqlServer(connectionString)
            .AddInterceptors(new TenantConnectionInterceptor(tenant)).Options, tenant);
        var siteIds = await db.Sites.ToDictionaryAsync(site => site.Name, site => site.SiteId);
        var known = (await db.Zones.Select(zone => new { zone.GatewayId, zone.Controller }).ToListAsync()).Select(zone => (zone.GatewayId, zone.Controller)).ToHashSet();
        foreach (var site in customer.Sites)
            db.Zones.AddRange(site.Zones.Where(zone => !known.Contains((site.GatewayId, zone.Controller))).Select(zone => new Zone
            {
                SiteId = siteIds[site.Name], GatewayId = site.GatewayId, Controller = zone.Controller, Name = zone.Name, Floor = zone.Floor,
            }));
        var emails = await db.Users.Select(user => user.Email).ToListAsync();
        foreach (var user in customer.Users.Where(user => !emails.Contains(user.Email)))
        {
            db.Logins.Add(new Login { Email = user.Email });
            db.Users.Add(new User { Email = user.Email, Name = user.Name, Role = user.Role, PasswordHash = Accounts.Hash(password) });
        }
        db.Audit("setup", "customer-onboarded", customer.Name, $"{customer.Sites.Count} sites, {customer.Users.Count} users");
        await db.SaveChangesAsync();
    }

    private static string Admin(IConfiguration configuration) => configuration.GetConnectionString("SqlAdmin")
        ?? throw new InvalidOperationException("ConnectionStrings:SqlAdmin is missing.");

    private sealed record FixedTenant(string Id) : ITenant;
}

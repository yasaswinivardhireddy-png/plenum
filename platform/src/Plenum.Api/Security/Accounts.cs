using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Plenum.Data;

namespace Plenum.Api.Security;

public static class PlenumClaims
{
    public const string Tenant = "tenant", TenantName = "tenant_name", Email = "email", Name = "name", Role = "role";

    public static string EmailAddress(this ClaimsPrincipal user) => user.FindFirstValue(Email)!;
}

/// <summary>The tenant of the signed-in user. It comes from the verified token and can never be chosen by a request.</summary>
public sealed class RequestTenant(IHttpContextAccessor accessor) : ITenant
{
    private string? chosen;

    public string Id => chosen ?? accessor.HttpContext?.User.FindFirstValue(PlenumClaims.Tenant)
        ?? throw new InvalidOperationException("There is no signed-in tenant.");

    /// <summary>For code that runs without a signed-in user: the sign-in itself and background work.</summary>
    public void Use(string tenantId) => chosen = tenantId;
}

/// <summary>Checks passwords and issues tokens.</summary>
public sealed class Accounts(PlenumDb db, RequestTenant tenant, IConfiguration configuration, TimeProvider clock)
{
    public const string Issuer = "plenum";
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(8);
    private static readonly PasswordHasher<string> Hasher = new();
    private static readonly string UnknownUserHash = Hash(Guid.NewGuid().ToString());

    public static string Hash(string password) => Hasher.HashPassword("", password);

    public static SymmetricSecurityKey SigningKey(IConfiguration configuration)
    {
        var key = Convert.FromBase64String(configuration["Auth:SigningKey"] ?? "");
        return key.Length >= 32 ? new SymmetricSecurityKey(key) : throw new InvalidOperationException("Auth:SigningKey needs at least 32 bytes (Base64).");
    }

    /// <summary>Returns null when the address or the password is wrong, without saying which.</summary>
    public async Task<Session?> SignInAsync(HttpContext http, string email, string password, CancellationToken stop)
    {
        var user = await FindAsync(email, stop);
        // An unknown address takes as long as a wrong password, so that nobody can find out who has an account.
        var result = Hasher.VerifyHashedPassword("", user?.PasswordHash ?? UnknownUserHash, password);
        if (user is null || user.Disabled || result == PasswordVerificationResult.Failed) return null;

        var tenantName = await db.Tenants.Select(row => row.Name).SingleAsync(stop);
        var identity = new ClaimsIdentity(
        [
            new(PlenumClaims.Email, user.Email), new(PlenumClaims.Name, user.Name), new(PlenumClaims.Role, user.Role),
            new(PlenumClaims.Tenant, user.TenantId), new(PlenumClaims.TenantName, tenantName),
        ], CookieAuthenticationDefaults.AuthenticationScheme, PlenumClaims.Name, PlenumClaims.Role);
        var expires = clock.GetUtcNow() + Lifetime;
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Issuer,
            Subject = identity,
            Expires = expires.UtcDateTime,
            SigningCredentials = new SigningCredentials(SigningKey(configuration), SecurityAlgorithms.HmacSha256),
        });

        // The API takes the token only. The cookie is for pages that the browser opens itself: the admin pages and the
        // work-order portal.
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity),
            new AuthenticationProperties { ExpiresUtc = expires, IsPersistent = false });
        db.Audit(user.Email, "sign-in", user.Email, "");
        await db.SaveChangesAsync(stop);
        return new Session(token, expires, new SessionUser(user.Email, user.Name, user.Role, user.TenantId, tenantName));
    }

    private async Task<User?> FindAsync(string email, CancellationToken stop)
    {
        await using (var connection = new Microsoft.Data.SqlClient.SqlConnection(configuration.GetConnectionString("Sql")))
        {
            await connection.OpenAsync(stop);
            await using var find = Sql.Command(connection, "EXEC dbo.FindTenantOfLogin @email;", ("@email", email));
            if (await find.ExecuteScalarAsync(stop) is not string tenantId) return null;
            tenant.Use(tenantId);
        }
        return await db.Users.AsNoTracking().SingleOrDefaultAsync(user => user.Email == email, stop);
    }
}

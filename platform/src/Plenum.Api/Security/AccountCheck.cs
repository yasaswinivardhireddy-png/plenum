using System.Security.Claims;
using Microsoft.Extensions.Caching.Memory;
using Plenum.Data;

namespace Plenum.Api.Security;

/// <summary>
/// A token is valid for hours, but somebody who has been disabled or given another role must lose the old rights sooner.
/// Every request therefore compares the token with the user's row, which is cached for a few seconds.
/// </summary>
public sealed class AccountCheck(IMemoryCache cache, IConfiguration configuration)
{
    public static readonly TimeSpan CacheTime = TimeSpan.FromSeconds(15);

    public async Task<bool> IsCurrentAsync(ClaimsPrincipal user, CancellationToken stop)
    {
        var role = await cache.GetOrCreateAsync($"role of {user.EmailAddress()}", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheTime;
            await using var connection = await Sql.OpenAsync(configuration.GetConnectionString("Sql")!, user.FindFirstValue(PlenumClaims.Tenant)!, stop);
            await using var command = Sql.Command(connection, "SELECT Role FROM dbo.Users WHERE Email = @email AND Disabled = 0;", ("@email", user.EmailAddress()));
            return await command.ExecuteScalarAsync(stop) as string;
        });
        return role is not null && role == user.FindFirstValue(PlenumClaims.Role);
    }

    /// <summary>Makes a change by an administrator count at once on this server.</summary>
    public void Forget(string email) => cache.Remove($"role of {email}");
}

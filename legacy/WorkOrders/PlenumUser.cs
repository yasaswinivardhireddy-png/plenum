using System.Security.Principal;

namespace Plenum.WorkOrders;

/// <summary>The person behind a page request, as named by the platform's proxy.</summary>
public sealed class PlenumUser : GenericPrincipal
{
    public PlenumUser(string name, string tenant, string role)
        : base(new GenericIdentity(name, "Plenum"), new[] { role })
    {
        Tenant = tenant;
        Role = role;
    }

    public string Tenant { get; }
    public string Role { get; }
    public bool CanEdit => IsInRole("Operator") || IsInRole("Admin");
}

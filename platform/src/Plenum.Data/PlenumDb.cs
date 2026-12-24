using Microsoft.EntityFrameworkCore;

namespace Plenum.Data;

public abstract class TenantRow
{
    public string TenantId { get; set; } = "";
}

public sealed class Tenant : TenantRow
{
    public required string Name { get; set; }
}

/// <summary>Finds the tenant at sign-in. Only ever inserted here; reading goes through a stored procedure.</summary>
public sealed class Login : TenantRow
{
    public required string Email { get; set; }
}

public sealed class User : TenantRow
{
    public int UserId { get; set; }
    public required string Email { get; set; }
    public required string Name { get; set; }
    public required string PasswordHash { get; set; }
    public required string Role { get; set; }
    public bool Disabled { get; set; }
}

public static class Roles
{
    public const string Viewer = "Viewer", Operator = "Operator", Admin = "Admin", Agent = "Agent";
    public const string CanOperate = Operator + "," + Admin;
    public static readonly string[] All = [Viewer, Operator, Admin, Agent];
}

public sealed class Site : TenantRow
{
    public int SiteId { get; set; }
    public required string Name { get; set; }
    public required string City { get; set; }
    public List<Zone> Zones { get; } = [];
}

public sealed class Zone : TenantRow
{
    public int ZoneId { get; set; }
    public int SiteId { get; set; }
    public Site Site { get; set; } = null!;
    public required string GatewayId { get; set; }
    public long Controller { get; set; }
    public required string Name { get; set; }
    public required string Floor { get; set; }
    public List<Alarm> Alarms { get; } = [];
}

public sealed class Alarm : TenantRow
{
    public long AlarmId { get; set; }
    public int ZoneId { get; set; }
    public Zone Zone { get; set; } = null!;
    public required string Kind { get; set; }
    public required string Severity { get; set; }
    public required string Detail { get; set; }
    public DateTime RaisedAt { get; set; }
    public DateTime? ClearedAt { get; set; }
    public string? AcknowledgedBy { get; set; }
    public DateTime? AcknowledgedAt { get; set; }
    public int? WorkOrder { get; set; }
    public string? Diagnosis { get; set; }
    public Proposal? Proposal { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class Proposal : TenantRow
{
    public const string Setpoint = "setpoint", WorkOrder = "work-order";
    public const string Pending = "pending", Approved = "approved", Rejected = "rejected";

    public long ProposalId { get; set; }
    public long AlarmId { get; set; }
    public Alarm Alarm { get; set; } = null!;
    public required string Action { get; set; }
    public decimal? CoolSetpoint { get; set; }
    public decimal? HeatSetpoint { get; set; }
    public required string Reason { get; set; }
    public string Status { get; set; } = Pending;
    public string? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
}

public sealed class SetpointChange : TenantRow
{
    public const string Sent = "sent", Confirmed = "confirmed", Failed = "failed";

    public Guid ChangeId { get; set; }
    public int ZoneId { get; set; }
    public decimal CoolSetpoint { get; set; }
    public decimal HeatSetpoint { get; set; }
    public required string Reason { get; set; }
    public required string RequestedBy { get; set; }
    public DateTime RequestedAt { get; set; }
    public required string Status { get; set; }
    public int? RoundTripMs { get; set; }
}

public sealed class AuditEntry : TenantRow
{
    public long AuditId { get; set; }
    public DateTime At { get; set; }
    public required string Actor { get; set; }
    public required string Action { get; set; }
    public required string Target { get; set; }
    public required string Detail { get; set; }
}

public sealed record GatewayRow(string GatewayId, int SiteId, string SiteName);

public sealed class PlenumDb(DbContextOptions<PlenumDb> options, ITenant tenant) : DbContext(options)
{
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Login> Logins => Set<Login>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Site> Sites => Set<Site>();
    public DbSet<Zone> Zones => Set<Zone>();
    public DbSet<Alarm> Alarms => Set<Alarm>();
    public DbSet<Proposal> Proposals => Set<Proposal>();
    public DbSet<SetpointChange> SetpointChanges => Set<SetpointChange>();
    public DbSet<AuditEntry> AuditLog => Set<AuditEntry>();

    /// <summary>Adds an entry to the audit log. It is saved together with the change it describes.</summary>
    public void Audit(string actor, string action, string target, string detail) => AuditLog.Add(new AuditEntry
    {
        At = DateTime.UtcNow,
        Actor = actor,
        Action = action,
        Target = target,
        Detail = detail.Length > 1000 ? detail[..1000] : detail,
    });

    /// <summary>The gateways of the tenant. The table itself is out of reach: it covers all tenants.</summary>
    public async Task<IReadOnlyList<GatewayRow>> GatewaysAsync(CancellationToken stop) =>
        await Database.SqlQuery<GatewayRow>($"EXEC dbo.ListGateways").ToListAsync(stop);

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        foreach (var entry in ChangeTracker.Entries<TenantRow>().Where(entry => entry.State == EntityState.Added))
            entry.Entity.TenantId = tenant.Id;
        foreach (var entry in ChangeTracker.Entries<Alarm>().Where(entry => entry.State == EntityState.Modified))
            entry.Entity.UpdatedAt = DateTime.UtcNow;
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Tenant>().HasKey(row => row.TenantId);
        modelBuilder.Entity<Login>().HasKey(row => row.Email);
        modelBuilder.Entity<SetpointChange>().HasKey(row => row.ChangeId);
        modelBuilder.Entity<SetpointChange>().Property(row => row.ChangeId).ValueGeneratedNever();
        modelBuilder.Entity<Proposal>().Property(row => row.Status).IsConcurrencyToken();  // Only one decision counts.
        modelBuilder.Entity<AuditEntry>().ToTable("AuditLog").HasKey(row => row.AuditId);
        modelBuilder.Entity<Alarm>().HasOne(alarm => alarm.Proposal).WithOne(proposal => proposal.Alarm)
            .HasForeignKey<Proposal>(proposal => proposal.AlarmId);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<decimal>().HavePrecision(4, 1);
        configurationBuilder.Properties<DateTime>().HaveColumnType("datetime2(3)").HaveConversion<UtcConverter>();
    }

    // SQL Server does not store the kind of a date. Everything here is UTC, and JSON should say so.
    private sealed class UtcConverter() : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime, DateTime>(
        value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
}

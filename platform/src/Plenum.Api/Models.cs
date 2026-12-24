using System.ComponentModel.DataAnnotations;
using Plenum.Contracts;

namespace Plenum.Api;

public sealed record SignInRequest([Required, EmailAddress] string Email, [Required] string Password);
public sealed record SessionUser(string Email, string Name, string Role, string TenantId, string TenantName);
public sealed record Session(string Token, DateTimeOffset ExpiresAt, SessionUser User);

public sealed record SiteView(int Id, string Name, string City, int Zones, int OpenAlarms);

public sealed record Point(
    DateTimeOffset At, double ZoneTemp, double CoolSetpoint, double HeatSetpoint, double Airflow, double Damper, double Reheat,
    double DischargeTemp, double SupplyTemp, bool Occupied)
{
    public static Point From(Reading reading) => new(reading.At, reading.ZoneTemp, reading.CoolSetpoint, reading.HeatSetpoint,
        reading.Airflow, reading.Damper, reading.Reheat, reading.DischargeTemp, reading.SupplyTemp, reading.Occupied);
}

public sealed record ZoneView(
    int Id, int SiteId, string SiteName, string Name, string Floor, long Controller, string GatewayId, bool Online,
    DateTimeOffset? LastSeen, int OpenAlarms, Point? Latest);

public sealed record SetpointRequest(double CoolSetpoint, double HeatSetpoint, [Required, StringLength(300, MinimumLength = 3)] string Reason);
public sealed record SetpointView(Guid ChangeId, string Status, double CoolSetpoint, double HeatSetpoint, int RoundTripMs);
public sealed record SetpointHistoryView(DateTime At, double CoolSetpoint, double HeatSetpoint, string By, string Reason, string Status);

public sealed record DiagnosisRequest(
    [Required, StringLength(40)] string Cause,
    [Range(0, 1)] double Confidence,
    [Required, StringLength(1000)] string Summary,
    [Required, MaxLength(10)] IReadOnlyList<string> Evidence,
    ProposalRequest? Proposal);
public sealed record ProposalRequest(
    [Required, AllowedValues("setpoint", "work-order")] string Action, double? CoolSetpoint, double? HeatSetpoint,
    [Required, StringLength(500)] string Reason);

public sealed record Diagnosis(string Cause, double Confidence, string Summary, IReadOnlyList<string> Evidence, string By, DateTimeOffset At);
public sealed record ProposalView(long Id, string Action, double? CoolSetpoint, double? HeatSetpoint, string Reason, string Status, string? DecidedBy);
public sealed record AlarmView(
    long Id, int ZoneId, string ZoneName, int SiteId, string SiteName, string Kind, string Severity, string Detail, DateTime RaisedAt,
    DateTime? ClearedAt, string? AcknowledgedBy, DateTime? AcknowledgedAt, int? WorkOrder, Diagnosis? Diagnosis, ProposalView? Proposal);
public sealed record AlarmPage(IReadOnlyList<AlarmView> Items, string? Next);

public sealed record GatewayView(string Id, int SiteId, string SiteName, bool Online, DateTimeOffset? LastSeen, int Controllers);
public sealed record ControllerView(
    string GatewayId, int SiteId, string SiteName, uint Instance, string Name, string Vendor, string Model, string Firmware, string Address,
    DateTimeOffset SeenAt, int? ZoneId, string? ZoneName, string? Floor);
public sealed record NewZone(
    [Required] string GatewayId, uint Controller, [Required, StringLength(100, MinimumLength = 1)] string Name,
    [Required, StringLength(40, MinimumLength = 1)] string Floor);
public sealed record ZoneChange([StringLength(100, MinimumLength = 1)] string? Name, [StringLength(40, MinimumLength = 1)] string? Floor);

public sealed record WorkOrderView(
    int Number, string Location, string Title, string Description, string Status, DateTime CreatedAt, DateTime? ClosedAt, string? Resolution);

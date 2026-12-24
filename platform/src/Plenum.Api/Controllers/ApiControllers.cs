using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Plenum.Api.Security;
using Plenum.Api.Services;
using Plenum.Data;

namespace Plenum.Api.Controllers;

[ApiController, Route("api/v1/auth")]
public sealed class AuthController(Accounts accounts) : ControllerBase
{
    [HttpPost("token"), AllowAnonymous, EnableRateLimiting(RateLimits.SignIn)]
    public async Task<Session> SignInAsync(SignInRequest request, CancellationToken stop) =>
        await accounts.SignInAsync(HttpContext, request.Email, request.Password, stop)
        ?? throw new ProblemException(StatusCodes.Status401Unauthorized, "The e-mail address or the password is wrong.");
}

[ApiController, Route("api/v1/sites")]
public sealed class SitesController(PlenumDb db) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<SiteView>> ListAsync(CancellationToken stop) => await db.Sites.AsNoTracking().OrderBy(site => site.Name)
        .Select(site => new SiteView(site.SiteId, site.Name, site.City, site.Zones.Count,
            site.Zones.SelectMany(zone => zone.Alarms).Count(alarm => alarm.ClearedAt == null)))
        .ToListAsync(stop);
}

[ApiController, Route("api/v1/zones")]
public sealed class ZonesController(PlenumDb db, ZoneReader zones, TelemetryStore telemetry, SetpointService setpoints, IWorkOrders workOrders, TimeProvider clock)
    : ControllerBase
{
    private static readonly TimeSpan LongestRange = TimeSpan.FromDays(7);

    [HttpGet]
    public Task<IReadOnlyList<ZoneView>> ListAsync(int? siteId, CancellationToken stop) => zones.AllAsync(siteId, stop);

    [HttpGet("{zoneId:int}", Name = "zone")]
    public Task<ZoneView> GetAsync(int zoneId, CancellationToken stop) => zones.OneAsync(zoneId, stop);

    [HttpGet("{zoneId:int}/telemetry")]
    public async Task<IReadOnlyList<Point>> TelemetryAsync(
        int zoneId, DateTimeOffset? from, DateTimeOffset? to, [Range(2, 2000)] int points = 240, CancellationToken stop = default)
    {
        var zone = await zones.OneAsync(zoneId, stop);
        var end = to ?? clock.GetUtcNow();
        var start = from ?? end - TimeSpan.FromHours(1);
        if (start >= end || end - start > LongestRange)
            throw new ProblemException(StatusCodes.Status422UnprocessableEntity, "Ask for a range of up to 7 days, with 'from' before 'to'.");
        return History.Average(await telemetry.ReadAsync(User.FindFirst(PlenumClaims.Tenant)!.Value, zone.SiteId, zoneId, start, end, stop), start, end, points);
    }

    [HttpPut("{zoneId:int}/setpoint"), Authorize(Roles = Roles.CanOperate)]
    public Task<SetpointView> ChangeSetpointAsync(
        int zoneId, SetpointRequest request, [FromHeader(Name = "Idempotency-Key"), Required] Guid? changeId, CancellationToken stop) =>
        setpoints.ChangeAsync(changeId!.Value, zoneId, request.CoolSetpoint, request.HeatSetpoint, request.Reason, User.EmailAddress(), stop);

    [HttpGet("{zoneId:int}/setpoints")]
    public async Task<IReadOnlyList<SetpointHistoryView>> SetpointsAsync(int zoneId, CancellationToken stop) => await db.SetpointChanges.AsNoTracking()
        .Where(change => change.ZoneId == zoneId).OrderByDescending(change => change.RequestedAt).Take(20)
        .Select(change => new SetpointHistoryView(change.RequestedAt, (double)change.CoolSetpoint, (double)change.HeatSetpoint, change.RequestedBy, change.Reason, change.Status))
        .ToListAsync(stop);

    [HttpGet("{zoneId:int}/work-orders")]
    public async Task<IReadOnlyList<WorkOrderView>> WorkOrdersAsync(int zoneId, CancellationToken stop)
    {
        var zone = await zones.OneAsync(zoneId, stop);
        return await workOrders.HistoryAsync(zone.SiteName, zone.Name, 20, stop);
    }

    [HttpPost, Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> CreateAsync(NewZone request, CancellationToken stop)
    {
        var gateway = (await db.GatewaysAsync(stop)).SingleOrDefault(row => row.GatewayId == request.GatewayId)
            ?? throw new ProblemException(StatusCodes.Status422UnprocessableEntity, $"There is no gateway '{request.GatewayId}'.");
        var zone = new Zone
        {
            SiteId = gateway.SiteId, GatewayId = gateway.GatewayId, Controller = request.Controller,
            Name = request.Name.Trim(), Floor = request.Floor.Trim(),
        };
        db.Zones.Add(zone);
        db.Audit(User.EmailAddress(), "controller-assigned", zone.Name, $"{request.GatewayId}/{request.Controller}");
        await SaveAsync(stop);
        return CreatedAtRoute("zone", new { zoneId = zone.ZoneId }, await zones.OneAsync(zone.ZoneId, stop));
    }

    [HttpPatch("{zoneId:int}"), Authorize(Roles = Roles.Admin)]
    public async Task<ZoneView> ChangeAsync(int zoneId, ZoneChange request, CancellationToken stop)
    {
        var zone = await db.Zones.SingleOrDefaultAsync(zone => zone.ZoneId == zoneId, stop) ?? throw ProblemException.NotFound($"Zone {zoneId}");
        db.Audit(User.EmailAddress(), "zone-changed", zone.Name, $"name '{request.Name ?? zone.Name}', floor '{request.Floor ?? zone.Floor}'");
        (zone.Name, zone.Floor) = (request.Name?.Trim() ?? zone.Name, request.Floor?.Trim() ?? zone.Floor);
        await SaveAsync(stop);
        return await zones.OneAsync(zoneId, stop);
    }

    [HttpDelete("{zoneId:int}"), Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> RemoveAsync(int zoneId, [FromServices] StateStore states, CancellationToken stop)
    {
        var zone = await db.Zones.SingleOrDefaultAsync(zone => zone.ZoneId == zoneId, stop) ?? throw ProblemException.NotFound($"Zone {zoneId}");
        db.Zones.Remove(zone);
        db.Audit(User.EmailAddress(), "controller-unassigned", zone.Name, $"{zone.GatewayId}/{zone.Controller}");
        await db.SaveChangesAsync(stop);
        await states.RemoveZoneAsync(zone.TenantId, zoneId, stop);
        return NoContent();
    }

    private async Task SaveAsync(CancellationToken stop)
    {
        try
        {
            await db.SaveChangesAsync(stop);
        }
        catch (DbUpdateException e) when (e.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 } sql)
        {
            throw new ProblemException(StatusCodes.Status409Conflict, sql.Message.Contains("UQ_Zones_Name", StringComparison.Ordinal)
                ? "This site already has a zone with that name." : "This controller is already assigned to a zone.");
        }
    }
}

[ApiController, Route("api/v1")]
public sealed class AlarmsController(AlarmService alarms) : ControllerBase
{
    [HttpGet("alarms")]
    public Task<AlarmPage> ListAsync(
        int? siteId, int? zoneId, long? cursor, [AllowedValues("open", "cleared", "all")] string state = "open", bool undiagnosed = false,
        [Range(1, 200)] int limit = 50, CancellationToken stop = default) =>
        alarms.ListAsync(state, siteId, zoneId, undiagnosed, cursor, limit, stop);

    [HttpGet("alarms/{alarmId:long}")]
    public async Task<AlarmView> GetAsync(long alarmId, CancellationToken stop) => AlarmService.View(await alarms.FindAsync(alarmId, stop));

    [HttpPost("alarms/{alarmId:long}/acknowledge"), Authorize(Roles = Roles.CanOperate)]
    public Task<AlarmView> AcknowledgeAsync(long alarmId, CancellationToken stop) => alarms.AcknowledgeAsync(alarmId, User.EmailAddress(), stop);

    [HttpPost("alarms/{alarmId:long}/work-order"), Authorize(Roles = Roles.CanOperate)]
    public Task<AlarmView> CreateWorkOrderAsync(long alarmId, CancellationToken stop) => alarms.CreateWorkOrderAsync(alarmId, User.EmailAddress(), stop);

    [HttpPut("alarms/{alarmId:long}/diagnosis"), Authorize(Roles = Roles.Agent)]
    public Task<AlarmView> DiagnoseAsync(long alarmId, DiagnosisRequest request, CancellationToken stop) => alarms.DiagnoseAsync(alarmId, request, User.EmailAddress(), stop);

    [HttpPost("proposals/{proposalId:long}/approve"), Authorize(Roles = Roles.CanOperate)]
    public Task<AlarmView> ApproveAsync(long proposalId, CancellationToken stop) => alarms.DecideAsync(proposalId, approve: true, User.EmailAddress(), stop);

    [HttpPost("proposals/{proposalId:long}/reject"), Authorize(Roles = Roles.CanOperate)]
    public Task<AlarmView> RejectAsync(long proposalId, CancellationToken stop) => alarms.DecideAsync(proposalId, approve: false, User.EmailAddress(), stop);
}

[ApiController, Route("api/v1"), Authorize(Roles = Roles.Admin)]
public sealed class CommissioningController(PlenumDb db, StateStore states, ITenant tenant, ZoneReader zones) : ControllerBase
{
    [HttpGet("gateways")]
    public async Task<IReadOnlyList<GatewayView>> GatewaysAsync(CancellationToken stop)
    {
        var lastSeen = (await states.GatewaysAsync(tenant.Id, stop)).ToDictionary(state => state.Id, state => (DateTimeOffset?)state.LastSeen);
        var found = (await states.ControllersAsync(tenant.Id, stop)).CountBy(controller => controller.GatewayId).ToDictionary();
        return [.. (await db.GatewaysAsync(stop)).Select(row => new GatewayView(row.GatewayId, row.SiteId, row.SiteName,
            zones.IsOnline(lastSeen.GetValueOrDefault(row.GatewayId)), lastSeen.GetValueOrDefault(row.GatewayId), found.GetValueOrDefault(row.GatewayId)))];
    }

    [HttpGet("controllers")]
    public async Task<IReadOnlyList<ControllerView>> ControllersAsync(CancellationToken stop)
    {
        var sites = (await db.GatewaysAsync(stop)).ToDictionary(row => row.GatewayId);
        var assigned = await db.Zones.AsNoTracking().ToDictionaryAsync(zone => (zone.GatewayId, zone.Controller), stop);
        return [.. (await states.ControllersAsync(tenant.Id, stop)).Where(found => sites.ContainsKey(found.GatewayId))
            .OrderBy(found => found.GatewayId).ThenBy(found => found.Info.Instance)
            .Select(found =>
            {
                var zone = assigned.GetValueOrDefault((found.GatewayId, found.Info.Instance));
                var site = sites[found.GatewayId];
                return new ControllerView(found.GatewayId, site.SiteId, site.SiteName, found.Info.Instance, found.Info.Name, found.Info.Vendor,
                    found.Info.Model, found.Info.Firmware, found.Info.Address, found.SeenAt, zone?.ZoneId, zone?.Name, zone?.Floor);
            })];
    }
}

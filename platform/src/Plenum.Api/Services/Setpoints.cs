using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Azure.Devices;
using Microsoft.Azure.Devices.Common.Exceptions;
using Microsoft.EntityFrameworkCore;
using Plenum.Contracts;
using Plenum.Data;

namespace Plenum.Api.Services;

/// <summary>Sends commands to the gateways.</summary>
public interface IDeviceCommands
{
    /// <exception cref="ProblemException">504 when the gateway is offline, 502 when the controller refused.</exception>
    Task<SetpointResult> ChangeSetpointAsync(string gatewayId, SetpointCommand command, CancellationToken stop);
}

/// <summary>Uses direct methods of Azure IoT Hub: a request with an answer, not a message that may arrive later.</summary>
public sealed class IotHubCommands(ServiceClient client) : IDeviceCommands
{
    public async Task<SetpointResult> ChangeSetpointAsync(string gatewayId, SetpointCommand command, CancellationToken stop)
    {
        var method = new CloudToDeviceMethod(SetpointCommand.Method, responseTimeout: TimeSpan.FromSeconds(15), connectionTimeout: TimeSpan.FromSeconds(5));
        method.SetPayloadJson(JsonSerializer.Serialize(command, MessageJson.Default.SetpointCommand));
        try
        {
            var answer = await client.InvokeDeviceMethodAsync(gatewayId, method, stop);
            var payload = answer.GetPayloadAsJson();
            if (answer.Status == 200) return JsonSerializer.Deserialize(payload, MessageJson.Default.SetpointResult)!;
            throw new ProblemException(StatusCodes.Status502BadGateway, JsonSerializer.Deserialize(payload, MessageJson.Default.CommandError)!.Error);
        }
        catch (IotHubException)
        {
            throw new ProblemException(StatusCodes.Status504GatewayTimeout, "The gateway of this building is offline. Nothing was changed.");
        }
    }
}

public sealed class SetpointService(PlenumDb db, IDeviceCommands devices, TimeProvider clock)
{
    /// <summary>
    /// Changes the setpoints of a zone and waits for the controller to confirm. The same change id always means the same
    /// change: a repeated request returns the first result, or tries again if there was none.
    /// </summary>
    public async Task<SetpointView> ChangeAsync(Guid changeId, int zoneId, double cool, double heat, string reason, string user, CancellationToken stop)
    {
        (cool, heat) = (Math.Round(cool, 1), Math.Round(heat, 1));
        if (SetpointCommand.Problem(cool, heat) is { } problem) throw new ProblemException(StatusCodes.Status422UnprocessableEntity, problem);
        var zone = await db.Zones.AsNoTracking().SingleOrDefaultAsync(zone => zone.ZoneId == zoneId, stop) ?? throw ProblemException.NotFound($"Zone {zoneId}");

        var change = await db.SetpointChanges.SingleOrDefaultAsync(row => row.ChangeId == changeId, stop)
            ?? await RequestAsync(zone, changeId, cool, heat, reason, user, stop);
        if (change.ZoneId != zoneId || change.CoolSetpoint != (decimal)cool || change.HeatSetpoint != (decimal)heat)
            throw new ProblemException(StatusCodes.Status422UnprocessableEntity, "This Idempotency-Key was already used for a different change.");
        if (change.Status == SetpointChange.Confirmed) return View(change);

        var started = Stopwatch.GetTimestamp();
        try
        {
            await devices.ChangeSetpointAsync(zone.GatewayId, new SetpointCommand((uint)zone.Controller, cool, heat), stop);
            change.Status = SetpointChange.Confirmed;
            change.RoundTripMs = (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            db.Audit(user, "setpoint-confirmed", zone.Name, $"after {change.RoundTripMs} ms");
        }
        catch (ProblemException e)
        {
            change.Status = SetpointChange.Failed;
            db.Audit(user, "setpoint-failed", zone.Name, e.Message);
            throw;
        }
        finally
        {
            // Also when the caller has gone away: the log must show what happened to the building.
            await db.SaveChangesAsync(CancellationToken.None);
        }
        return View(change);
    }

    // Two copies of the same request can arrive at the same moment. The primary key lets one of them in, and the other
    // continues with the row of the first.
    private async Task<SetpointChange> RequestAsync(Zone zone, Guid changeId, double cool, double heat, string reason, string user, CancellationToken stop)
    {
        var change = new SetpointChange
        {
            ChangeId = changeId, ZoneId = zone.ZoneId, CoolSetpoint = (decimal)cool, HeatSetpoint = (decimal)heat, Reason = reason,
            RequestedBy = user, RequestedAt = clock.GetUtcNow().UtcDateTime, Status = SetpointChange.Sent,
        };
        db.SetpointChanges.Add(change);
        db.Audit(user, "setpoint-requested", zone.Name, $"cool {cool:0.0}, heat {heat:0.0}: {reason}");
        try
        {
            await db.SaveChangesAsync(stop);
            return change;
        }
        catch (DbUpdateException e) when (e.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
        {
            foreach (var entry in db.ChangeTracker.Entries().Where(entry => entry.State == EntityState.Added).ToList()) entry.State = EntityState.Detached;
            return await db.SetpointChanges.SingleAsync(row => row.ChangeId == changeId, stop);
        }
    }

    /// <summary>A change id that is always the same for the same proposal, so that approving it twice changes nothing twice.</summary>
    public static Guid ChangeIdOf(Proposal proposal) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"proposal:{proposal.TenantId}:{proposal.ProposalId}")).AsSpan(0, 16));

    private static SetpointView View(SetpointChange change) =>
        new(change.ChangeId, change.Status, (double)change.CoolSetpoint, (double)change.HeatSetpoint, change.RoundTripMs ?? 0);
}

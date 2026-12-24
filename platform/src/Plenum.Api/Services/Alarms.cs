using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Plenum.Data;

namespace Plenum.Api.Services;

public sealed class AlarmService(PlenumDb db, SetpointService setpoints, IWorkOrders workOrders, TimeProvider clock)
{
    public static AlarmView View(Alarm alarm) => new(alarm.AlarmId, alarm.ZoneId, alarm.Zone.Name, alarm.Zone.SiteId, alarm.Zone.Site.Name,
        alarm.Kind, alarm.Severity, alarm.Detail, alarm.RaisedAt, alarm.ClearedAt, alarm.AcknowledgedBy, alarm.AcknowledgedAt, alarm.WorkOrder,
        alarm.Diagnosis is null ? null : JsonSerializer.Deserialize<Diagnosis>(alarm.Diagnosis, JsonSerializerOptions.Web),
        alarm.Proposal is not { } proposal ? null : new ProposalView(proposal.ProposalId, proposal.Action, (double?)proposal.CoolSetpoint,
            (double?)proposal.HeatSetpoint, proposal.Reason, proposal.Status, proposal.DecidedBy));

    public async Task<Alarm> FindAsync(long alarmId, CancellationToken stop) =>
        await db.Alarms.Include(alarm => alarm.Zone.Site).Include(alarm => alarm.Proposal).SingleOrDefaultAsync(alarm => alarm.AlarmId == alarmId, stop)
        ?? throw ProblemException.NotFound($"Alarm {alarmId}");

    public async Task<AlarmPage> ListAsync(string state, int? siteId, int? zoneId, bool undiagnosed, long? before, int limit, CancellationToken stop)
    {
        var query = db.Alarms.AsNoTracking().Include(alarm => alarm.Zone.Site).Include(alarm => alarm.Proposal).AsQueryable();
        if (state == "open") query = query.Where(alarm => alarm.ClearedAt == null);
        if (state == "cleared") query = query.Where(alarm => alarm.ClearedAt != null);
        if (siteId is not null) query = query.Where(alarm => alarm.Zone.SiteId == siteId);
        if (zoneId is not null) query = query.Where(alarm => alarm.ZoneId == zoneId);
        if (undiagnosed) query = query.Where(alarm => alarm.Diagnosis == null);
        if (before is not null) query = query.Where(alarm => alarm.AlarmId < before);
        // Continues after the last alarm of the page before. Unlike page numbers, this neither skips nor repeats an alarm
        // when new ones arrive in between.
        var rows = await query.OrderByDescending(alarm => alarm.AlarmId).Take(limit + 1).ToListAsync(stop);
        return new AlarmPage([.. rows.Take(limit).Select(View)], rows.Count > limit ? $"{rows[limit - 1].AlarmId}" : null);
    }

    public async Task<AlarmView> AcknowledgeAsync(long alarmId, string user, CancellationToken stop)
    {
        var alarm = await FindAsync(alarmId, stop);
        if (alarm.AcknowledgedAt is null)
        {
            (alarm.AcknowledgedBy, alarm.AcknowledgedAt) = (user, clock.GetUtcNow().UtcDateTime);
            db.Audit(user, "alarm-acknowledged", alarm.Zone.Name, $"alarm {alarmId}");
            await db.SaveChangesAsync(stop);
        }
        return View(alarm);
    }

    public async Task<AlarmView> CreateWorkOrderAsync(long alarmId, string user, CancellationToken stop)
    {
        var alarm = await FindAsync(alarmId, stop);
        await CreateWorkOrderAsync(alarm, user, stop);
        await db.SaveChangesAsync(stop);
        return View(alarm);
    }

    public async Task<AlarmView> DiagnoseAsync(long alarmId, DiagnosisRequest request, string user, CancellationToken stop)
    {
        var alarm = await FindAsync(alarmId, stop);
        if (alarm.Proposal is { Status: not Proposal.Pending })
            throw new ProblemException(StatusCodes.Status409Conflict, "Somebody has already decided on the proposal for this alarm.");
        if (request.Proposal is { Action: Proposal.Setpoint } wanted
            && Contracts.SetpointCommand.Problem(wanted.CoolSetpoint ?? double.NaN, wanted.HeatSetpoint ?? double.NaN) is { } problem)
            throw new ProblemException(StatusCodes.Status422UnprocessableEntity, problem);

        alarm.Diagnosis = JsonSerializer.Serialize(
            new Diagnosis(request.Cause, request.Confidence, request.Summary, request.Evidence, user, clock.GetUtcNow()), JsonSerializerOptions.Web);
        if (alarm.Proposal is not null) db.Proposals.Remove(alarm.Proposal);
        alarm.Proposal = request.Proposal is null ? null : new Proposal
        {
            Action = request.Proposal.Action,
            CoolSetpoint = (decimal?)request.Proposal.CoolSetpoint,
            HeatSetpoint = (decimal?)request.Proposal.HeatSetpoint,
            Reason = request.Proposal.Reason,
        };
        db.Audit(user, "alarm-diagnosed", alarm.Zone.Name, $"alarm {alarmId}: {request.Cause}");
        await db.SaveChangesAsync(stop);
        return View(alarm);
    }

    /// <summary>Carries a proposal out, or turns it down. A person decides; the agent that made it cannot.</summary>
    public async Task<AlarmView> DecideAsync(long proposalId, bool approve, string user, CancellationToken stop)
    {
        var alarmId = await db.Proposals.Where(row => row.ProposalId == proposalId).Select(row => (long?)row.AlarmId).SingleOrDefaultAsync(stop)
            ?? throw ProblemException.NotFound($"Proposal {proposalId}");
        var alarm = await FindAsync(alarmId, stop);
        var proposal = alarm.Proposal!;
        var decision = approve ? Proposal.Approved : Proposal.Rejected;
        if (proposal.Status == decision) return View(alarm);
        if (proposal.Status != Proposal.Pending)
            throw new ProblemException(StatusCodes.Status409Conflict, $"{proposal.DecidedBy} has already decided: {proposal.Status}.");

        // Both actions can be repeated safely. If one fails, the proposal stays open and can be approved again.
        if (approve && proposal.Action == Proposal.Setpoint)
            await setpoints.ChangeAsync(SetpointService.ChangeIdOf(proposal), alarm.ZoneId, (double)proposal.CoolSetpoint!, (double)proposal.HeatSetpoint!,
                $"Approved proposal: {proposal.Reason}"[..Math.Min(300, proposal.Reason.Length + 19)], user, stop);
        else if (approve)
            await CreateWorkOrderAsync(alarm, user, stop);

        (proposal.Status, proposal.DecidedBy, proposal.DecidedAt) = (decision, user, clock.GetUtcNow().UtcDateTime);
        alarm.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        db.Audit(user, $"proposal-{decision}", alarm.Zone.Name, $"alarm {alarmId}: {proposal.Action}");
        try
        {
            await db.SaveChangesAsync(stop);
            return View(alarm);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ProblemException(StatusCodes.Status409Conflict, "Somebody else has just decided on this proposal.");
        }
    }

    private async Task CreateWorkOrderAsync(Alarm alarm, string user, CancellationToken stop)
    {
        if (alarm.WorkOrder is not null) return;
        var diagnosis = View(alarm).Diagnosis;
        alarm.WorkOrder = await workOrders.CreateAsync(new NewWorkOrder($"alarm-{alarm.AlarmId}", alarm.Zone.Site.Name, alarm.Zone.Name,
            $"{alarm.Zone.Name}: {alarm.Kind.Replace('-', ' ')}", diagnosis is null ? alarm.Detail : $"{alarm.Detail}\n\n{diagnosis.Summary}",
            alarm.Severity switch { "high" => 1, "medium" => 2, _ => 3 }), stop);
        db.Audit(user, "work-order-created", alarm.Zone.Name, $"alarm {alarm.AlarmId}: work order {alarm.WorkOrder}");
    }
}

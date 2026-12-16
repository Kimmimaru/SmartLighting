using System.Data;
using System.Security.Claims;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Application.Repairs;
using SmartLighting.Domain.Entities;
using SmartLighting.Infrastructure.Data;
using SmartLighting.Infrastructure.History;
using SmartLighting.Infrastructure.Identity;
using SmartLighting.Infrastructure.Lighting;

namespace SmartLighting.Infrastructure.Repairs;

public sealed class RepairConflict(string message) : Exception(message);
public sealed record DispatchRequest(string Action, string? Version = null, Guid? Technician = null,
    string? Comment = null, string? Reason = null);
public sealed record WorkReport(string WorkType, string Description, string Result, DateTime PerformedUtc);

public sealed class RepairService(SmartLightingDbContext db, LiveService live, DomainAuditService audit)
{
    public const string Unavailable = "Модуль завдань ще не налаштовано";
    private const string Changed = "Стан події або завдання змінився. Перевірте актуальну картку.";
    private static Guid Author(ClaimsPrincipal principal, string role)
    {
        if (!principal.IsInRole(role) || !Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var who))
            throw new UnauthorizedAccessException();
        return who;
    }

    private async Task Apply(long incidentId, bool needsTasks,
        Func<Incident, IncidentAssignment?, Task> change)
    {
        try
        {
            await using var tx = db.Database.CurrentTransaction == null
                ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable) : null;
            await live.RequireTest();
            if (needsTasks && !await db.HasTasks()) throw new RepairConflict(Unavailable);
            // Serialize changes for this incident, including the first assignment (no row yet).
            var incident = await db.Incidents.FromSqlInterpolated(
                $"SELECT * FROM dbo.Incidents WITH (UPDLOCK,HOLDLOCK) WHERE IncidentId={incidentId}")
                .SingleOrDefaultAsync() ?? throw new RepairConflict(Changed);
            var latest = needsTasks ? await db.IncidentAssignments.Where(x => x.IncidentId == incidentId)
                .OrderByDescending(x => x.AssignmentId).FirstOrDefaultAsync() : null;
            await change(incident, latest);
            await db.SaveChangesAsync();
            if (tx != null) await tx.CommitAsync();
        }
        catch (DeskError e) { throw new RepairConflict(e.Message); }
        catch (DbUpdateException) { throw new RepairConflict(Changed); }
        catch (SqlException ex) when (ex.Number is 1205 or 1222 or 2601 or 2627)
        { throw new RepairConflict(Changed); }
    }

    public Task Dispatch(ClaimsPrincipal principal, long id, DispatchRequest request)
    {
        var who = Author(principal, "Dispatcher");
        return Apply(id, request.Action != "ack", async (incident, latest) =>
        {
            if (!await db.Staff().AnyAsync(x => x.Id == who && x.Dispatcher)) throw new UnauthorizedAccessException();
            if (incident.ResolvedAt != null) throw new RepairConflict("Подію вже закрито сигналом відновлення.");
            var now = LiveService.Now;
            await db.ObserveStaff(now,who);
            void Acknowledge()
            {
                if (incident.AcknowledgedAt != null) return;
                incident.AcknowledgedAt = now;
                incident.AcknowledgedByUserId = who;
                audit.AddForPrincipal(principal, "IncidentAcknowledged", "Incident", id.ToString(),
                    newValues: new { incident.AcknowledgedAt });
            }
            if (request.Action == "ack")
            {
                if (incident.AcknowledgedAt != null) throw new RepairConflict("Сповіщення вже підтверджено.");
                Acknowledge();
                return;
            }
            if (request.Version != RepairRules.Version(latest)) throw new RepairConflict(Changed);
            var active = RepairRules.Active(latest);
            if (request.Action is not ("assign" or "cancel") || !RepairRules.CanAssign(incident,latest)
                || (!active && request.Action == "cancel")) throw new RepairConflict(Changed);
            if (active)
            {
                if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > 500)
                    throw new RepairConflict("Вкажіть причину скасування або зміни виконавця.");
                if (request.Action == "assign" && latest!.TechnicianUserId == request.Technician)
                    throw new RepairConflict("Для перепризначення виберіть іншого техніка.");
                latest!.CancelledByUserId = who;
                latest.CancelledAt = now;
                latest.CancelReason = request.Reason.Trim();
                audit.AddForPrincipal(principal,"AssignmentCancelled","IncidentAssignment",latest.AssignmentId.ToString(),
                    newValues:new { id,latest.TechnicianUserId },reason:latest.CancelReason);
                // Release the filtered unique key first. The whole transaction still rolls back on failure.
                await db.SaveChangesAsync();
                if (request.Action == "cancel") return;
            }
            var recipient = await db.Staff().SingleOrDefaultAsync(x => x.Id == request.Technician && x.Technician);
            if (recipient == null) throw new RepairConflict("Технік більше недоступний. Оновіть список виконавців.");
            if (request.Comment?.Length > 1000) throw new RepairConflict("Коментар має містити до 1000 символів.");
            if (recipient.Id != who) await db.ObserveStaff(now,recipient.Id);
            Acknowledge();
            var job = new IncidentAssignment {
                IncidentId=id, DispatcherUserId=who, TechnicianUserId=recipient.Id, AssignedAt=now,
                Comment=request.Comment?.Trim()
            };
            db.IncidentAssignments.Add(job);
            await db.SaveChangesAsync();
            audit.AddForPrincipal(principal, active ? "IncidentReassigned" : "IncidentAssigned",
                "IncidentAssignment",job.AssignmentId.ToString(),newValues:new { id,job.TechnicianUserId });
        });
    }

    public async Task Finish(ClaimsPrincipal principal, long assignmentId, WorkReport work)
    {
        var who = Author(principal,"Technician");
        if (!await live.IsTest() || !await db.HasTasks()) throw new RepairConflict(Unavailable);
        var incidentId = await db.IncidentAssignments.AsNoTracking()
            .Where(x => x.AssignmentId == assignmentId && x.TechnicianUserId == who)
            .Select(x => (long?)x.IncidentId).SingleOrDefaultAsync() ?? throw new UnauthorizedAccessException();
        await Apply(incidentId,true,async (incident, latest) =>
        {
            if (!await db.Staff().AnyAsync(x => x.Id == who && x.Technician)) throw new UnauthorizedAccessException();
            if (!RepairRules.CanFinish(latest,who,assignmentId)) throw new RepairConflict(Changed);
            var now = LiveService.Now;
            if (work.PerformedUtc < latest!.AssignedAt || work.PerformedUtc > now ||
                work.WorkType.Trim().Length is < 1 or > 100 || work.Description.Trim().Length is < 1 or > 2000 ||
                work.Result.Trim().Length is < 1 or > 1000)
                throw new RepairConflict("Перевірте поля й час виконання роботи. Він має бути між призначенням і поточним часом.");
            await db.ObserveStaff(now,who);
            var record = new MaintenanceRecord { DeviceId=incident.DeviceId, IncidentId=incidentId,
                TechnicianUserId=who, PerformedAt=work.PerformedUtc, CreatedAt=now, WorkType=work.WorkType.Trim(),
                Description=work.Description.Trim(), Result=work.Result.Trim() };
            db.MaintenanceRecords.Add(record);
            latest.Work = record;
            latest.ReportedAt = now;
            await db.SaveChangesAsync();
            audit.AddForPrincipal(principal,"RepairReported","IncidentAssignment",assignmentId.ToString(),
                newValues:new { incidentId,record.MaintenanceId,record.DeviceId,record.PerformedAt,record.TechnicianUserId });
        });
    }
}

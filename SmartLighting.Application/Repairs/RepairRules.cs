using SmartLighting.Domain.Entities;

namespace SmartLighting.Application.Repairs;

public static class RepairRules
{
    public static bool Active(IncidentAssignment? a) => a is { CancelledAt: null, ReportedAt: null };
    public static bool CanFinish(IncidentAssignment? a, Guid who, long id) =>
        Active(a) && a!.TechnicianUserId == who && a.AssignmentId == id;

    // Only business changes invalidate the dispatcher form. Heartbeats do not.
    public static string Version(IncidentAssignment? a) => a == null ? "none" :
        $"{a.AssignmentId}-{a.CancelledAt?.Ticks}-{a.ReportedAt?.Ticks}-{a.FailedAgainAt?.Ticks}";

    public static bool CanAssign(Incident incident, IncidentAssignment? previous) =>
        incident.ResolvedAt == null && (previous?.ReportedAt == null || previous.FailedAgainAt != null);

    public static bool IsLaterSignal(IncidentAssignment? a, DateTime occurred, DateTime received) =>
        a?.ReportedAt is DateTime reported && occurred > reported && received > reported;

    // Called only for the same open incident after the frame/timeout checks in LiveService.
    public static void RecordSignal(Incident incident, IncidentAssignment? latest, bool bad,
        DeviceMessage? signal, DateTime received)
    {
        if (incident.ResolvedAt != null || signal is { ProcessingStatus: not "Accepted" }) return;
        if (latest?.ReportedAt != null)
        {
            // Timeout detection uses server time. Device observations use the original timestamp.
            var occurred = signal?.OccurredAt ?? received;
            if (!IsLaterSignal(latest, occurred, received)) return;
            if (bad) latest.FailedAgainAt ??= occurred;
        }
        if (bad)
        {
            incident.LastDetectedAt = received;
            incident.OccurrenceCount++;
        }
        else if (signal != null)
        {
            incident.ResolvedAt = received;
            incident.ResolutionMessage = signal;
            incident.ResolutionDetails = "Стенд підтвердив відновлення.";
        }
    }

    public static string Status(Incident i, IncidentAssignment? a, bool available = true) =>
        i.ResolvedAt != null ? "Відновлення підтверджено" :
        a == null || a.CancelledAt != null ? "Не призначено" :
        a.FailedAgainAt != null ? "Збій триває" :
        a.ReportedAt != null ? "Очікуємо перевірки" :
        available ? "Призначено" : "Потрібне перепризначення";

    public static string Severity(string level) => level switch {
        "Critical" => "Критична", "Warning" => "Попередження", _ => "Інформаційна" };
}

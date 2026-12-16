namespace SmartLighting.Domain.Entities;

public sealed class IncidentAssignment
{
    public long AssignmentId { get; set; }
    public long IncidentId { get; set; }
    public Guid DispatcherUserId { get; set; }
    public Guid TechnicianUserId { get; set; }
    public DateTime AssignedAt { get; set; }
    public string? Comment { get; set; }
    public DateTime? CancelledAt { get; set; }
    public Guid? CancelledByUserId { get; set; }
    public string? CancelReason { get; set; }
    public long? MaintenanceId { get; set; }
    public DateTime? ReportedAt { get; set; }
    public DateTime? FailedAgainAt { get; set; }
    // Compatibility with the existing CK_IA_Mail constraint. New assignments stay in the application.
    public string MailStatus { get; set; } = "Skipped";
    public int MailAttempts { get; set; }
    public DateTime? MailAt { get; set; }
    public byte[] RowVersion { get; set; } = null!;
    public Incident Incident { get; set; } = null!;
    public MaintenanceRecord? Work { get; set; }
}

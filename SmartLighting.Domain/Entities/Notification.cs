namespace SmartLighting.Domain.Entities;

// Збережені зв’язки архіву. Нові події та призначення не створюють цих записів.
public sealed class Notification
{
    public long NotificationId { get; set; }
    public string Kind { get; set; } = "";
    public long? IncidentId { get; set; }
    public Incident? Incident { get; set; }
    public long? AssignmentId { get; set; }
    public IncidentAssignment? Assignment { get; set; }
    public Guid RecipientId { get; set; }
    public string Mode { get; set; } = null!;
    public string Status { get; set; } = null!;
    public int Attempts { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[] RowVersion { get; set; } = null!;
}

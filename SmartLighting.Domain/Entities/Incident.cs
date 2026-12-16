using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class Incident
{
    public long IncidentId { get; set; }

    public int DeviceId { get; set; }

    public string IncidentType { get; set; } = null!;

    public string CauseKey { get; set; } = null!;

    public string Severity { get; set; } = null!;

    public string Description { get; set; } = null!;

    public DateTime OpenedAt { get; set; }

    public DateTime LastDetectedAt { get; set; }

    public int OccurrenceCount { get; set; }

    public long? OpenedByMessageId { get; set; }

    public DateTime? AcknowledgedAt { get; set; }

    public Guid? AcknowledgedByUserId { get; set; }

    public DateTime? ResolvedAt { get; set; }

    public long? ResolutionMessageId { get; set; }

    public string? ResolutionDetails { get; set; }

    public byte[] RowVersion { get; set; } = null!;

    public virtual Device Device { get; set; } = null!;

    public virtual ICollection<MaintenanceRecord> MaintenanceRecords { get; set; } = new List<MaintenanceRecord>();

    public virtual DeviceMessage? OpenedByMessage { get; set; }

    public virtual DeviceMessage? ResolutionMessage { get; set; }
}

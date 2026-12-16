using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class MaintenanceRecord
{
    public long MaintenanceId { get; set; }

    public int DeviceId { get; set; }

    public long? IncidentId { get; set; }

    public Guid TechnicianUserId { get; set; }

    public string WorkType { get; set; } = null!;

    public string Description { get; set; } = null!;

    public string Result { get; set; } = null!;

    public DateTime PerformedAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? UpdatedAt { get; set; }

    public byte[] RowVersion { get; set; } = null!;

    public virtual Device Device { get; set; } = null!;

    public virtual Incident? Incident { get; set; }
}

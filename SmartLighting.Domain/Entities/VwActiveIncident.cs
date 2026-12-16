using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class VwActiveIncident
{
    public long IncidentId { get; set; }

    public int DeviceId { get; set; }

    public string DeviceCode { get; set; } = null!;

    public string DeviceName { get; set; } = null!;

    public byte DeviceType { get; set; }

    public string IncidentType { get; set; } = null!;

    public string CauseKey { get; set; } = null!;

    public string Severity { get; set; } = null!;

    public string Description { get; set; } = null!;

    public DateTime OpenedAt { get; set; }

    public DateTime LastDetectedAt { get; set; }

    public int OccurrenceCount { get; set; }

    public DateTime? AcknowledgedAt { get; set; }

    public Guid? AcknowledgedByUserId { get; set; }

    public string NotificationStatus { get; set; } = null!;
}

using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class VwMaintenanceHistory
{
    public long MaintenanceId { get; set; }

    public int DeviceId { get; set; }

    public string DeviceCode { get; set; } = null!;

    public string DeviceName { get; set; } = null!;

    public long? IncidentId { get; set; }

    public Guid TechnicianUserId { get; set; }

    public string LastName { get; set; } = null!;

    public string FirstName { get; set; } = null!;

    public string? MiddleName { get; set; }

    public string WorkType { get; set; } = null!;

    public string Description { get; set; } = null!;

    public string Result { get; set; } = null!;

    public DateTime PerformedAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? UpdatedAt { get; set; }
}

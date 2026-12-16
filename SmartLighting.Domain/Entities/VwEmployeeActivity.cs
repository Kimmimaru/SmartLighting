using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class VwEmployeeActivity
{
    public Guid UserId { get; set; }

    public string FirstName { get; set; } = null!;

    public string LastName { get; set; } = null!;

    public string? MiddleName { get; set; }

    public bool IsActive { get; set; }

    public long? ControlOperationCount { get; set; }

    public long? AcknowledgedIncidentCount { get; set; }

    public long? MaintenanceCount { get; set; }

    public long? AuditCount { get; set; }
}

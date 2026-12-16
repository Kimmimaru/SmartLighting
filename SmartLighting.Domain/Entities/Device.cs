using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class Device
{
    public int DeviceId { get; set; }

    public byte DeviceType { get; set; }

    public string DeviceCode { get; set; } = null!;

    public string Name { get; set; } = null!;

    public string? SerialNumber { get; set; }

    public string? Model { get; set; }

    public bool IsSimulated { get; set; }

    public DateTime RegisteredAt { get; set; }

    public DateTime? DeactivatedAt { get; set; }

    public bool? IsActive { get; set; }

    public virtual ICollection<Controller> Controllers { get; set; } = new List<Controller>();

    public virtual ICollection<DeviceMessage> DeviceMessages { get; set; } = new List<DeviceMessage>();

    public virtual ICollection<Incident> Incidents { get; set; } = new List<Incident>();

    public virtual ICollection<Luminaire> Luminaires { get; set; } = new List<Luminaire>();

    public virtual ICollection<MaintenanceRecord> MaintenanceRecords { get; set; } = new List<MaintenanceRecord>();

    public virtual ICollection<Sensor> Sensors { get; set; } = new List<Sensor>();
}

using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class Sensor
{
    public int DeviceId { get; set; }

    public byte DeviceType { get; set; }

    public int SensorTypeId { get; set; }

    public decimal MinValue { get; set; }

    public decimal MaxValue { get; set; }

    public int SamplingIntervalSeconds { get; set; }

    public virtual Device Device { get; set; } = null!;

    public virtual ICollection<SensorAssignment> SensorAssignments { get; set; }
     = new List<SensorAssignment>();

    public virtual SensorType SensorType { get; set; } = null!;
}

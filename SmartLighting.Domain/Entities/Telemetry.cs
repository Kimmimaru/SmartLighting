using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class Telemetry
{
    public long MessageId { get; set; }

    public string MessageType { get; set; } = null!;

    public long SensorAssignmentId { get; set; }

    public decimal? Value { get; set; }

    public virtual DeviceMessage DeviceMessage { get; set; } = null!;

    public virtual SensorAssignment SensorAssignment { get; set; } = null!;
}

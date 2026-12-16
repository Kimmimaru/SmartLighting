using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class SensorType
{
    public int SensorTypeId { get; set; }

    public string Code { get; set; } = null!;

    public string Name { get; set; } = null!;

    public string Unit { get; set; } = null!;

    public string? Description { get; set; }

    public virtual ICollection<Sensor> Sensors { get; set; } = new List<Sensor>();
}

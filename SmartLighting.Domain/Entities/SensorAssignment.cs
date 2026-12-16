using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class SensorAssignment
{
    public long SensorAssignmentId { get; set; }

    public int SensorId { get; set; }

    public int LuminaireId { get; set; }

    public DateTime ValidFrom { get; set; }

    public DateTime? ValidTo { get; set; }

    public Guid? AssignedByUserId { get; set; }

    public virtual Luminaire Luminaire { get; set; } = null!;

    public virtual Sensor Sensor { get; set; } = null!;

    public virtual ICollection<Telemetry> Telemetries { get; set; } = new List<Telemetry>();
}

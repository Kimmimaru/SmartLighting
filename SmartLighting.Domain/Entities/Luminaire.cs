using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class Luminaire
{
    public int DeviceId { get; set; }

    public byte DeviceType { get; set; }

    public decimal RatedPowerW { get; set; }

    public DateOnly? InstallationDate { get; set; }

    public long LastCommandVersion { get; set; }

    public byte[] RowVersion { get; set; } = null!;

    public virtual ICollection<ControlOperation> ControlOperations { get; set; } = new List<ControlOperation>();

    public virtual Device Device { get; set; } = null!;

    public virtual ICollection<LuminaireAssignment> LuminaireAssignments { get; set; }
      = new List<LuminaireAssignment>();

    public virtual ICollection<SensorAssignment> SensorAssignments { get; set; } = new List<SensorAssignment>();
}

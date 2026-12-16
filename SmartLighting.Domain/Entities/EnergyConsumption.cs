using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class EnergyConsumption
{
    public long EnergyRecordId { get; set; }

    public long AssignmentId { get; set; }

    public DateTime IntervalStart { get; set; }

    public DateTime IntervalEnd { get; set; }

    public decimal? EnergyKwh { get; set; }

    public decimal? BaselineEnergyKwh { get; set; }

    public string Source { get; set; } = null!;

    public string DataQuality { get; set; } = null!;

    public bool IsComparable { get; set; }

    public DateTime UpdatedAt { get; set; }

    public virtual LuminaireAssignment Assignment { get; set; } = null!;
}

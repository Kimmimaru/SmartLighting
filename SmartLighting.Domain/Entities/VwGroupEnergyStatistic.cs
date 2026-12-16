using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class VwGroupEnergyStatistic
{
    public int ZoneId { get; set; }

    public int? GroupId { get; set; }

    public long? IntervalCount { get; set; }

    public long? KnownIntervals { get; set; }

    public long? CompleteIntervals { get; set; }

    public long? TotalDurationMs { get; set; }

    public long? CompleteDurationMs { get; set; }

    public decimal? KnownEnergyKwh { get; set; }

    public decimal? ComparableEnergyKwh { get; set; }

    public decimal? ComparableBaselineKwh { get; set; }

    public decimal? MeasuredEnergyKwh { get; set; }

    public decimal? CalculatedEnergyKwh { get; set; }
}

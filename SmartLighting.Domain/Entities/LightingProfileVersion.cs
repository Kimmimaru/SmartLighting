using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class LightingProfileVersion
{
    public int ProfileVersionId { get; set; }

    public int ProfileId { get; set; }

    public int VersionNumber { get; set; }

    public decimal LuxOnThreshold { get; set; }

    public decimal LuxOffThreshold { get; set; }

    public decimal DayBrightness { get; set; }

    public decimal BaseBrightness { get; set; }

    public decimal MotionBrightness { get; set; }

    public int MotionHoldSeconds { get; set; }

    public int ThresholdHoldSeconds { get; set; }

    public decimal FallbackNightBrightness { get; set; }

    public decimal FallbackDayBrightness { get; set; }

    public TimeOnly FallbackNightStart { get; set; }

    public TimeOnly FallbackNightEnd { get; set; }

    public int TelemetryStaleSeconds { get; set; }

    public DateTime CreatedAt { get; set; }

    public Guid? CreatedByUserId { get; set; }

    public virtual ICollection<LightingCommand> LightingCommands { get; set; } = new List<LightingCommand>();

    public virtual ICollection<LuminaireAssignment> LuminaireAssignments { get; set; } = new List<LuminaireAssignment>();

    public virtual ICollection<LuminaireStateHistory> LuminaireStateHistories { get; set; } = new List<LuminaireStateHistory>();

    public virtual LightingProfile Profile { get; set; } = null!;
}

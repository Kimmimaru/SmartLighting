using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class LuminaireStateHistory
{
    public long StateId { get; set; }

    public long MessageId { get; set; }

    public string MessageType { get; set; } = null!;

    public long AssignmentId { get; set; }

    public int? ProfileVersionId { get; set; }

    public long? CommandId { get; set; }

    public long? ReportedCommandVersion { get; set; }

    public decimal? ActualBrightness { get; set; }

    public string? ControlMode { get; set; }

    public string HealthStatus { get; set; } = null!;

    public string? TransitionReason { get; set; }

    public string DataQuality { get; set; } = null!;

    public bool IsCurrentEligible { get; set; }

    public virtual LuminaireAssignment Assignment { get; set; } = null!;

    public virtual LightingCommand? Command { get; set; }

    public virtual DeviceMessage DeviceMessage { get; set; } = null!;

    public virtual LightingProfileVersion? ProfileVersion { get; set; }
}

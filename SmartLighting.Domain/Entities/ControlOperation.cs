using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class ControlOperation
{
    public long OperationId { get; set; }

    public Guid? InitiatedByUserId { get; set; }

    public string OperationType { get; set; } = null!;

    public string? Source { get; set; }

    public int? TargetGroupId { get; set; }

    public int? TargetLuminaireId { get; set; }

    public decimal? RequestedBrightness { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? ExpiresAt { get; set; }

    public string? Reason { get; set; }

    public virtual ICollection<LightingCommand> LightingCommands { get; set; } = new List<LightingCommand>();

    public virtual LightingGroup? TargetGroup { get; set; }

    public virtual Luminaire? TargetLuminaire { get; set; }
}

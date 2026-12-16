using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class LightingCommand
{
    public long CommandId { get; set; }

    public long OperationId { get; set; }

    public int LuminaireId { get; set; }

    public long AssignmentId { get; set; }

    public int? ProfileVersionId { get; set; }

    public long CommandVersion { get; set; }

    public decimal TargetBrightness { get; set; }

    public string TargetMode { get; set; } = null!;

    public string TransitionReason { get; set; } = null!;

    public string ExecutionStatus { get; set; } = null!;

    public string? ManualModeStatus { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime ValidUntil { get; set; }

    public DateTime? SentAt { get; set; }

    public DateTime? CompletedAt { get; set; }

    public DateTime? ManualEndedAt { get; set; }

    public string? ErrorMessage { get; set; }

    public byte[] RowVersion { get; set; } = null!;

    public virtual ICollection<CommandAcknowledgement> CommandAcknowledgements { get; set; } = new List<CommandAcknowledgement>();

    public virtual LuminaireAssignment LuminaireAssignment { get; set; } = null!;

    public virtual ICollection<LuminaireStateHistory> LuminaireStateHistories { get; set; } = new List<LuminaireStateHistory>();

    public virtual ControlOperation Operation { get; set; } = null!;

    public virtual LightingProfileVersion? ProfileVersion { get; set; }
}

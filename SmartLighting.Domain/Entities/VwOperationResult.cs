using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class VwOperationResult
{
    public long OperationId { get; set; }

    public Guid? InitiatedByUserId { get; set; }

    public string? Source { get; set; }

    public string OperationType { get; set; } = null!;

    public int? TargetGroupId { get; set; }

    public int? TargetLuminaireId { get; set; }

    public decimal? RequestedBrightness { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? ExpiresAt { get; set; }

    public long? TotalCommands { get; set; }

    public long? ConfirmedCommands { get; set; }

    public long? PendingCommands { get; set; }

    public long? FailedCommands { get; set; }

    public string OperationStatus { get; set; } = null!;
}

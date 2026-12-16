using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class AuditLog
{
    public long AuditId { get; set; }

    public Guid? UserId { get; set; }

    public int? ControllerId { get; set; }

    public string ActorType { get; set; } = null!;

    public string Action { get; set; } = null!;

    public string? EntityType { get; set; }

    public string? EntityId { get; set; }

    public string? PreviousValues { get; set; }

    public string? NewValues { get; set; }

    public string? EffectiveRolesJson { get; set; }

    public string Result { get; set; } = null!;

    public string? Reason { get; set; }

    public DateTime CreatedAt { get; set; }

    public virtual Controller? Controller { get; set; }
}

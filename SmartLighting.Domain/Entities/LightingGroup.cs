using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class LightingGroup
{
    public int GroupId { get; set; }

    public int ZoneId { get; set; }

    public int? ProfileId { get; set; }

    public string Name { get; set; } = null!;

    public string? Description { get; set; }

    public bool IsActive { get; set; }

    public virtual ICollection<ControlOperation> ControlOperations { get; set; } = new List<ControlOperation>();

    public virtual ICollection<LuminaireAssignment> LuminaireAssignments { get; set; } = new List<LuminaireAssignment>();

    public virtual LightingProfile? Profile { get; set; }

    public virtual Zone Zone { get; set; } = null!;
}

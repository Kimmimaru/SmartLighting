using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class LightingProfile
{
    public int ProfileId { get; set; }

    public string Name { get; set; } = null!;

    public string? Description { get; set; }

    public bool IsDefault { get; set; }

    public bool IsActive { get; set; }

    public Guid? CreatedByUserId { get; set; }

    public DateTime CreatedAt { get; set; }

    public virtual ICollection<LightingGroup> LightingGroups { get; set; } = new List<LightingGroup>();

    public virtual ICollection<LightingProfileVersion> LightingProfileVersions { get; set; } = new List<LightingProfileVersion>();

    public virtual ICollection<LuminaireAssignment> LuminaireAssignments { get; set; } = new List<LuminaireAssignment>();
}

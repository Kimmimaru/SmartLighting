using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class Zone
{
    public int ZoneId { get; set; }

    public int CityId { get; set; }

    public int? StreetId { get; set; }

    public string Name { get; set; } = null!;

    public string? AddressHint { get; set; }

    public string? Description { get; set; }

    public decimal? CenterLatitude { get; set; }

    public decimal? CenterLongitude { get; set; }

    public bool IsActive { get; set; }

    public virtual City City { get; set; } = null!;

    public virtual ICollection<LightingGroup> LightingGroups { get; set; } = new List<LightingGroup>();

    public virtual ICollection<LuminaireAssignment> LuminaireAssignments { get; set; } = new List<LuminaireAssignment>();

    public virtual Street? Street { get; set; }
}

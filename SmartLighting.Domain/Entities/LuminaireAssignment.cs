using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class LuminaireAssignment
{
    public long AssignmentId { get; set; }

    public int LuminaireId { get; set; }

    public int ControllerId { get; set; }

    public int ZoneId { get; set; }

    public int? GroupId { get; set; }

    public int? IndividualProfileId { get; set; }

    public int EffectiveProfileVersionId { get; set; }

    public decimal RatedPowerAtAssignmentW { get; set; }

    public decimal Latitude { get; set; }

    public decimal Longitude { get; set; }

    public string? AddressHint { get; set; }

    public string LocationSource { get; set; } = null!;

    public DateTime ValidFrom { get; set; }

    public DateTime? ValidTo { get; set; }

    public Guid? AssignedByUserId { get; set; }

    public virtual Controller Controller { get; set; } = null!;

    public virtual LightingProfileVersion EffectiveProfileVersion { get; set; } = null!;

    public virtual ICollection<EnergyConsumption> EnergyConsumptions { get; set; } = new List<EnergyConsumption>();

    public virtual LightingProfile? IndividualProfile { get; set; }

    public virtual ICollection<LightingCommand> LightingCommands { get; set; } = new List<LightingCommand>();

    public virtual LightingGroup? LightingGroup { get; set; }

    public virtual Luminaire Luminaire { get; set; } = null!;

    public virtual ICollection<LuminaireStateHistory> LuminaireStateHistories { get; set; } = new List<LuminaireStateHistory>();

    public virtual Zone Zone { get; set; } = null!;
}

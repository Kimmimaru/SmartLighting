using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class VwCurrentLuminaireState
{
    public int LuminaireId { get; set; }

    public string DeviceCode { get; set; } = null!;

    public string Name { get; set; } = null!;

    public bool? IsActive { get; set; }

    public bool IsSimulated { get; set; }

    public long? AssignmentId { get; set; }

    public int? ZoneId { get; set; }

    public string? ZoneName { get; set; }

    public int? CityId { get; set; }

    public string? CityName { get; set; }

    public int? StreetId { get; set; }

    public string? StreetName { get; set; }

    public int? GroupId { get; set; }

    public string? GroupName { get; set; }

    public int? ControllerId { get; set; }

    public decimal? Latitude { get; set; }

    public decimal? Longitude { get; set; }

    public string? AddressHint { get; set; }

    public int? AssignedProfileVersionId { get; set; }

    public DateTime? ControllerLastSeenAt { get; set; }

    public string ControllerConnectionStatus { get; set; } = null!;

    public DateTime? LastStateAt { get; set; }

    public DateTime? LastStateReceivedAt { get; set; }

    public decimal? LastKnownBrightness { get; set; }

    public string? LastKnownMode { get; set; }

    public string? LastKnownHealthStatus { get; set; }

    public int? LastAppliedProfileVersionId { get; set; }

    public decimal? ActualBrightness { get; set; }

    public string StateFreshness { get; set; } = null!;

    public long? LastCommandId { get; set; }

    public long? LastIssuedVersion { get; set; }

    public decimal? LastRequestedBrightness { get; set; }

    public string? LastRequestedMode { get; set; }

    public string? LastCommandStatus { get; set; }

    public string? ManualModeStatus { get; set; }

    public DateTime? LastCommandValidUntil { get; set; }
}

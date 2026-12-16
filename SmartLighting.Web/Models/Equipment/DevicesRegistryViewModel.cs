
using Microsoft.AspNetCore.Mvc.Rendering;
using SmartLighting.Domain.Entities;

namespace SmartLighting.Web.Models;

public class DevicesRegistryViewModel
{
    public string? ControllerSearch { get; set; }

    public string? SensorSearch { get; set; }

    public int? SensorTypeId { get; set; }

    public int? ControllerId { get; set; }

    public int? SensorId { get; set; }

    public int? LuminaireId { get; set; }

    public List<SelectListItem> SensorTypes { get; set; }
        = new();

    public List<ControllerRegistryItem> Controllers { get; set; }
        = new();

    public List<SensorRegistryItem> Sensors { get; set; }
        = new();
}

public class ControllerRegistryItem
{
    public int DeviceId { get; set; }

    public string DeviceCode { get; set; } = "";

    public string Name { get; set; } = "";

    public string? FirmwareVersion { get; set; }

    public bool? IsActive { get; set; }

    public bool IsSimulated { get; set; }

    public DateTime? LastSeenAt { get; set; }

    public DateTime? CredentialRevokedAt { get; set; }

    public string ConnectionStatus { get; set; } = "";

    public int LuminaireCount { get; set; }
}

public class SensorRegistryItem
{
    public int DeviceId { get; set; }

    public string DeviceCode { get; set; } = "";

    public string Name { get; set; } = "";

    public string TypeCode { get; set; } = "";

    public string TypeName { get; set; } = "";

    public string Unit { get; set; } = "";

    public bool? IsActive { get; set; }

    public bool IsSimulated { get; set; }

    public decimal MinValue { get; set; }

    public decimal MaxValue { get; set; }

    public int SamplingIntervalSeconds { get; set; }

    public long? SensorAssignmentId { get; set; }

    public int? LuminaireId { get; set; }

    public string? LuminaireCode { get; set; }

    public VwTelemetryDetail? LastMeasurement { get; set; }
}

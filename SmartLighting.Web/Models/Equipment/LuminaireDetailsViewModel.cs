
using SmartLighting.Domain.Entities;

namespace SmartLighting.Web.Models;

public class LuminaireDetailsViewModel
{
    public VwCurrentLuminaireState State { get; set; } = null!;

    public Luminaire Luminaire { get; set; } = null!;

    public LuminaireConfigurationViewModel? Configuration { get; set; }

    public string? AssignedProfile { get; set; }

    public string? AppliedProfile { get; set; }

    public List<ConnectedSensorViewModel> Sensors { get; set; }
        = new();
}

public class LuminaireConfigurationViewModel
{
    public long AssignmentId { get; set; }

    public string ControllerCode { get; set; } = "";

    public string ControllerName { get; set; } = "";

    public string? FirmwareVersion { get; set; }

    public decimal RatedPowerAtAssignmentW { get; set; }

    public string LocationSource { get; set; } = "";

    public DateTime ValidFrom { get; set; }

    public DateTime? ValidTo { get; set; }
}

public class ConnectedSensorViewModel
{
    public int SensorId { get; set; }

    public long SensorAssignmentId { get; set; }

    public string DeviceCode { get; set; } = "";

    public string Name { get; set; } = "";

    public string TypeCode { get; set; } = "";

    public string TypeName { get; set; } = "";

    public string Unit { get; set; } = "";

    public bool? IsActive { get; set; }

    public decimal MinValue { get; set; }

    public decimal MaxValue { get; set; }

    public int SamplingIntervalSeconds { get; set; }

    public DateTime ValidFrom { get; set; }

    public VwTelemetryDetail? LastMeasurement { get; set; }
}


namespace SmartLighting.Web.Models;

public class ControllerReplacementViewModel
{
    public int OldControllerId { get; set; }

    public string OldDeviceCode { get; set; } = "";

    public string? FirmwareVersion { get; set; }

    public int? NewControllerId { get; set; }

    public string? Reason { get; set; }

    public bool Confirmed { get; set; }

    public string Stamp { get; set; } = "";

    public List<ControllerReplacementCandidate> Candidates
    { get; set; } = new();

    public List<ControllerReplacementLamp> Luminaires
    { get; set; } = new();

    public List<string> Blockers
    { get; set; } = new();

    public bool CanReplace =>
        Blockers.Count == 0 &&
        Candidates.Count > 0 &&
        Luminaires.Count > 0;
}

public class ControllerReplacementCandidate
{
    public int DeviceId { get; set; }

    public string DeviceCode { get; set; } = "";

    public string Name { get; set; } = "";

    public string? FirmwareVersion { get; set; }
}

public class ControllerReplacementLamp
{
    public int LuminaireId { get; set; }

    public long AssignmentId { get; set; }

    public string DeviceCode { get; set; } = "";

    public string ZoneName { get; set; } = "";

    public string? GroupName { get; set; }

    public decimal RatedPowerW { get; set; }

    public int? EffectiveProfileVersionId { get; set; }

    public int SensorCount { get; set; }
}

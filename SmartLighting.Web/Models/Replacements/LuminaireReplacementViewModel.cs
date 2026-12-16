
namespace SmartLighting.Web.Models;

public class LuminaireReplacementViewModel
{
    public int OldLuminaireId { get; set; }

    public string OldDeviceCode { get; set; } = "";

    public long AssignmentId { get; set; }

    public string ControllerCode { get; set; } = "";

    public string ZoneName { get; set; } = "";

    public string? GroupName { get; set; }

    public string? ProfileName { get; set; }

    public decimal OldRatedPowerW { get; set; }

    public decimal Latitude { get; set; }

    public decimal Longitude { get; set; }

    public int? NewLuminaireId { get; set; }

    public bool? TransferSensors { get; set; }

    public bool Confirmed { get; set; }

    public string? Reason { get; set; }

    public string Stamp { get; set; } = "";

    public List<LuminaireReplacementCandidate> Candidates
    { get; set; } = new();

    public List<LuminaireReplacementSensor> Sensors
    { get; set; } = new();

    public List<string> Blockers
    { get; set; } = new();

    public bool CanReplace =>
        Blockers.Count == 0 && Candidates.Count > 0;
}

public class LuminaireReplacementCandidate
{
    public int DeviceId { get; set; }

    public string DeviceCode { get; set; } = "";

    public string Name { get; set; } = "";

    public decimal RatedPowerW { get; set; }
}

public class LuminaireReplacementSensor
{
    public long AssignmentId { get; set; }

    public int SensorId { get; set; }

    public string DeviceCode { get; set; } = "";

    public string TypeName { get; set; } = "";

    public bool IsActive { get; set; }

    public bool CanTransfer { get; set; }
}

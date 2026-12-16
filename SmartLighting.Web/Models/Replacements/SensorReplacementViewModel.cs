
namespace SmartLighting.Web.Models;

public class SensorReplacementViewModel
{
    public int OldSensorId { get; set; }

    public string OldDeviceCode { get; set; } = "";

    public string SensorTypeName { get; set; } = "";

    public int LuminaireId { get; set; }

    public string LuminaireCode { get; set; } = "";

    public long AssignmentId { get; set; }

    public decimal MinValue { get; set; }

    public decimal MaxValue { get; set; }

    public string Unit { get; set; } = "";

    public int SamplingIntervalSeconds { get; set; }

    public int? NewSensorId { get; set; }

    public string? Reason { get; set; }

    public bool Confirmed { get; set; }

    public string Stamp { get; set; } = "";

    public List<SensorReplacementCandidate> Candidates
    { get; set; } = new();

    public List<string> Blockers
    { get; set; } = new();

    public bool CanReplace =>
        Blockers.Count == 0 &&
        Candidates.Count > 0;
}

public class SensorReplacementCandidate
{
    public int DeviceId { get; set; }

    public string DeviceCode { get; set; } = "";

    public string Name { get; set; } = "";

    public decimal MinValue { get; set; }

    public decimal MaxValue { get; set; }

    public int SamplingIntervalSeconds { get; set; }
}

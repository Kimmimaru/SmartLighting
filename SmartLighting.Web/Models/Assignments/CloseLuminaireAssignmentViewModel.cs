namespace SmartLighting.Web.Models;

public class CloseLuminaireAssignmentViewModel
{
    public int LuminaireId { get; set; }

    public long AssignmentId { get; set; }

    public long ExpectedAssignmentId { get; set; }

    public string DeviceCode { get; set; } = "";

    public string DeviceName { get; set; } = "";

    public string ControllerCode { get; set; } = "";

    public string ZoneName { get; set; } = "";

    public DateTime ValidFrom { get; set; }

    public string? Reason { get; set; }

    public List<string> ConnectedSensors { get; set; }
        = new();

    public List<string> Blockers { get; set; }
        = new();

    public bool CanClose => Blockers.Count == 0;
}
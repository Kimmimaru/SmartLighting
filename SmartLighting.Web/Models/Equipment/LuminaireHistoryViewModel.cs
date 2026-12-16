
namespace SmartLighting.Web.Models;

public class LuminaireHistoryViewModel
{
    public int LuminaireId { get; set; }

    public string DeviceCode { get; set; } = "";

    public string DeviceName { get; set; } = "";

    public List<LuminaireHistoryItem> Items { get; set; }
        = new();
}

public class LuminaireHistoryItem
{
    public long AssignmentId { get; set; }
    public int ControllerId { get; set; }
    public int EffectiveProfileVersionId { get; set; }
    public int ProfileId { get; set; }
    public int? IndividualProfileId { get; set; }
    public Guid? AssignedBy { get; set; }
    public SmartLighting.Infrastructure.History.Site Site { get; set; } = null!;
    public string InitialLabels { get; set; } = "";

    public string ControllerCode { get; set; } = "";

    public string CityName { get; set; } = "";

    public string? StreetName { get; set; }

    public string ZoneName { get; set; } = "";

    public string? GroupName { get; set; }

    public string? AddressHint { get; set; }

    public decimal Latitude { get; set; }

    public decimal Longitude { get; set; }

    public string LocationSource { get; set; } = "";

    public decimal RatedPowerW { get; set; }

    public string ProfileName { get; set; } = "";

    public int ProfileVersionNumber { get; set; }

    public string? IndividualProfileName { get; set; }

    public DateTime ValidFrom { get; set; }

    public DateTime? ValidTo { get; set; }


}

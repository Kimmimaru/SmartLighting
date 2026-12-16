
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace SmartLighting.Web.Models;

public class LuminaireAssignmentFormViewModel
{
    public int LuminaireId { get; set; }

    public string? DeviceCode { get; set; }

    public string? DeviceName { get; set; }

    public decimal RatedPowerW { get; set; }

    public bool HasHistory { get; set; }

    [Required(ErrorMessage = "Оберіть контролер.")]
    public int? ControllerId { get; set; }

    [Required(ErrorMessage = "Оберіть ділянку.")]
    public int? ZoneId { get; set; }

    public int? GroupId { get; set; }

    [Required(ErrorMessage = "Вкажіть широту.")]
    public string? Latitude { get; set; }

    [Required(ErrorMessage = "Вкажіть довготу.")]
    public string? Longitude { get; set; }

    [StringLength(300)]
    public string? AddressHint { get; set; }

    public string LocationSource { get; set; } = "Simulated";

    [StringLength(1000)]
    public string? Reason { get; set; }

    public List<SelectListItem> Controllers { get; set; }
        = new();

    public List<SelectListItem> Zones { get; set; }
        = new();

    public List<SelectListItem> Groups { get; set; }
        = new();

    public long? ExpectedAssignmentId { get; set; }

    public bool IsEdit => ExpectedAssignmentId.HasValue;

    public int? IndividualProfileId { get; set; }

    public string? NewRatedPowerW { get; set; }

    public List<SelectListItem> Profiles { get; set; }
        = new();

    public long? ExpectedClosedAssignmentId { get; set; }

    public bool IsReopen => !IsEdit && HasHistory;
}

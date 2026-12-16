
using Microsoft.AspNetCore.Mvc.Rendering;
using SmartLighting.Domain.Entities;

namespace SmartLighting.Web.Models;

public class EquipmentIndexViewModel
{
    public string? Search { get; set; }

    public int? CityId { get; set; }

    public int? StreetId { get; set; }

    public int? ZoneId { get; set; }

    public int? GroupId { get; set; }

    public string? ConnectionStatus { get; set; }

    public string? StateFreshness { get; set; }

    public List<SelectListItem> Cities { get; set; } = new();

    public List<SelectListItem> Streets { get; set; } = new();

    public List<SelectListItem> Zones { get; set; } = new();

    public List<SelectListItem> Groups { get; set; } = new();

    public List<VwCurrentLuminaireState> Luminaires { get; set; } = new();

    public int? ControllerId { get; set; }

    public List<SelectListItem> Controllers { get; set; } = new();
}

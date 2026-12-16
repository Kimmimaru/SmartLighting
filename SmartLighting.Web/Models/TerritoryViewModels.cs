
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace SmartLighting.Web.Models;

public class TerritoryIndexViewModel
{
    public string Kind { get; set; } = "City";

    public List<TerritoryListItem> Items { get; set; }
        = new();
}

public class TerritoryListItem
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public string? Parent { get; set; }

    public string? Details { get; set; }

    public bool IsActive { get; set; }
}

public class TerritoryFormViewModel
{
    public string? Stamp { get; set; }

    public int Id { get; set; }

    public string Kind { get; set; } = "City";

    [Required(ErrorMessage = "Вкажіть назву.")]
    [StringLength(200)]
    public string Name { get; set; } = "";

    [StringLength(150)]
    public string? Region { get; set; }

    [StringLength(2)]
    public string? CountryCode { get; set; } = "UA";

    [StringLength(100)]
    public string? TimeZoneId { get; set; } =
        "FLE Standard Time";

    public int? CityId { get; set; }

    public int? StreetId { get; set; }

    public int? ZoneId { get; set; }

    [StringLength(300)]
    public string? AddressHint { get; set; }

    [StringLength(1000)]
    public string? Description { get; set; }

    public string? CenterLatitude { get; set; }

    public string? CenterLongitude { get; set; }

    public bool IsActive { get; set; } = true;

    public List<SelectListItem> Cities { get; set; }
        = new();

    public List<SelectListItem> Streets { get; set; }
        = new();

    public List<SelectListItem> Zones { get; set; }
        = new();
}

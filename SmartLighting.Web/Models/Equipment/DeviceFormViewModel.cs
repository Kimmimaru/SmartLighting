
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace SmartLighting.Web.Models;

public class DeviceFormViewModel
{
    public int Id { get; set; }

    public byte DeviceType { get; set; } = 2;

    [Required(ErrorMessage = "Вкажіть код пристрою.")]
    [StringLength(50)]
    public string DeviceCode { get; set; } = "";

    [Required(ErrorMessage = "Вкажіть назву пристрою.")]
    [StringLength(150)]
    public string Name { get; set; } = "";

    [StringLength(100)]
    public string? SerialNumber { get; set; }

    [StringLength(150)]
    public string? Model { get; set; }

    public bool IsSimulated { get; set; } = true;

    public bool IsActive { get; set; } = true;

    // Контролер

    [StringLength(50)]
    public string? FirmwareVersion { get; set; }

    // Світильник

    public string? RatedPowerW { get; set; }

    [DataType(DataType.Date)]
    public DateOnly? InstallationDate { get; set; }

    // Датчик

    public int? SensorTypeId { get; set; }

    public string? MinValue { get; set; }

    public string? MaxValue { get; set; }

    public List<SelectListItem> SensorTypes { get; set; }
        = new();

    // Захист від збереження застарілої форми

    public string? Stamp { get; set; }

    [StringLength(1000)]
    public string? Reason { get; set; }
}

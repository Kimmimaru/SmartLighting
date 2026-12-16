
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace SmartLighting.Web.Models;

public class SensorAssignmentViewModel
{
    public int SensorId { get; set; }

    public string? DeviceCode { get; set; }

    public string? DeviceName { get; set; }

    public string? SensorTypeName { get; set; }

    public bool IsActive { get; set; }

    public bool IsSimulated { get; set; }

    public bool HasScheduledAssignments { get; set; }

    // Поточний світильник

    public int? CurrentLuminaireId { get; set; }

    public string? CurrentLuminaireCode { get; set; }

    // Нова прив'язка.
    // Значення 0 означає від'єднання.

    [Required(ErrorMessage = "Оберіть світильник або від'єднання.")]
    public int? TargetLuminaireId { get; set; }

    [Required]
    public string? Stamp { get; set; }

    [StringLength(1000)]
    public string? Reason { get; set; }

    // Вибір датчика з картки світильника

    public int? PickerLuminaireId { get; set; }

    public string? PickerLuminaireCode { get; set; }

    public List<SelectListItem> AvailableSensors { get; set; }
        = new();

    public List<SelectListItem> Luminaires { get; set; }
        = new();

    public List<SensorAssignmentHistoryItem> History { get; set; }
        = new();
}

public class SensorAssignmentHistoryItem
{
    public string InitialNames { get; set; } = "";
    public long SensorAssignmentId { get; set; }

    public int LuminaireId { get; set; }

    public string LuminaireCode { get; set; } = "";

    public string LuminaireName { get; set; } = "";

    public DateTime ValidFrom { get; set; }

    public DateTime? ValidTo { get; set; }

    public Guid? AssignedByUserId { get; set; }
}

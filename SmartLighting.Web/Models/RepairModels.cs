using System.ComponentModel.DataAnnotations;
using SmartLighting.Domain.Entities;
using SmartLighting.Infrastructure.Repairs;
using SmartLighting.Infrastructure.History;

namespace SmartLighting.Web.Models;

public record EventList(List<Incident> Items, string? Search, string Filter, int Page, bool Ready);
public record TaskList(List<IncidentAssignment> Items, string? Search, string Filter, int Page, bool Ready);
public record EventCard(Incident Incident, List<IncidentAssignment> Jobs, Dictionary<Guid,Person> Staff,
    EquipmentLocation Location, bool Ready, bool Test, HistoryNames Names,
    Dictionary<EquipmentPoint,EquipmentLocation> Locations)
{
    public string CurrentName(Guid? id) => id.HasValue && Staff.TryGetValue(id.Value,out var person)
        ? person.FullName : "Працівник недоступний";
}
public record TaskCard(IncidentAssignment Job, EquipmentLocation Location, string Dispatcher,
    string CurrentDispatcher, string Technician, bool Test, EquipmentLocation? WorkLocation, string? Worker);

public sealed class DispatchForm
{
    [Required] public string Kind { get; set; } = "";
    public string? Version { get; set; }
    public Guid? Technician { get; set; }
    [StringLength(1000)] public string? Comment { get; set; }
    [StringLength(500)] public string? Reason { get; set; }
}

public sealed class FinishForm
{
    [Required(ErrorMessage="Вкажіть вид роботи."), StringLength(100,ErrorMessage="До 100 символів.")]
    public string WorkType { get; set; } = "";
    [Required(ErrorMessage="Опишіть виконані дії."), StringLength(2000,ErrorMessage="До 2000 символів.")]
    public string Description { get; set; } = "";
    [Required(ErrorMessage="Вкажіть результат."), StringLength(1000,ErrorMessage="До 1000 символів.")]
    public string Result { get; set; } = "";
    [Required(ErrorMessage="Вкажіть час виконання.")]
    public DateTime? Performed { get; set; }
}

using SmartLighting.Domain.Entities;

namespace SmartLighting.Web.Models;

public class AuditIndexViewModel
{
    public SmartLighting.Infrastructure.History.HistoryNames Names { get; set; } = new([]);
    public string? Search { get; set; }
    public int Page { get; set; }
    public bool More { get; set; }

    public Guid? UserId { get; set; }

    public string? EventAction { get; set; }

    public string? Result { get; set; }

    public DateTime? FromLocal { get; set; }

    public DateTime? ToLocal { get; set; }

    public List<AuditLog> Records { get; set; } = new();

    public Dictionary<Guid, string> Users { get; set; } = new();

    public List<string> Actions { get; set; } = new();
}

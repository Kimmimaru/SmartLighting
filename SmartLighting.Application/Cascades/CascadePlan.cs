using System.Security.Claims;
using System.Text.Json.Serialization;

namespace SmartLighting.Application.Cascades;

public readonly record struct Target(string Kind, int Id)
{
    public bool IsDevice => Kind is "Controller" or "Luminaire" or "Sensor";
    public bool Valid => Id > 0 && (IsDevice || Kind is "City" or "Street" or "Zone" or "Group");
    public string Title => Kind switch
    {
        "City" => "Місто", "Street" => "Вулиця", "Zone" => "Ділянка",
        "Group" => "Група", "Controller" => "Контролер",
        "Luminaire" => "Світильник", "Sensor" => "Датчик", _ => "Невідомо"
    };
    public override string ToString() => $"{Title} №{Id}";
}

public record CascadeRequest(Target Root, string Mode, long? SourceId)
{
    public bool Restore => Mode == "Restore";
    public bool Valid => Root.Valid && (Restore ? SourceId > 0 : Mode == "Deactivate" && SourceId == null);
}

public record Item(Target Key, string Name, bool Active, Target? Parent = null,
    int? CityId = null, int? ProfileId = null, bool? Simulated = null,
    DateTime? InactiveSince = null, DateTime? RevokedAt = null, decimal? Power = null,
    DateTime? RegisteredAt = null);

public record LampLink(long Id, int Lamp, int Controller, int Zone, int? Group, int? Individual,
    int Version, decimal Power, decimal Latitude, decimal Longitude, string? Address,
    string LocationSource, DateTime From, DateTime? To);
public record SensorLink(long Id, int Sensor, int Lamp, DateTime From, DateTime? To);
public record NewSettings(long OldId, int Profile, int Version, decimal Power);
public record Branch(Item Item, Target? Parent, bool Change, long LastTransition);
public record Source(long Id, DateTime At, Target? Owner = null, bool Removed = false);
public record Catalog(List<Item> Roots, List<Source> Operations);

public sealed class CascadePlan(CascadeRequest request)
{
    public CascadeRequest Request { get; } = request;
    public DateTime? SourceTime { get; set; }
    public List<Branch> Tree { get; } = [];
    public List<Item> Related { get; } = [];
    public List<LampLink> ExternalConfigurations { get; } = [];
    public List<LampLink> Lamps { get; } = [];
    public List<SensorLink> Sensors { get; } = [];
    public List<NewSettings> Settings { get; } = [];
    public List<string> Blockers { get; } = [];
    [JsonIgnore] public string Stamp { get; set; } = "";
    [JsonIgnore] public DateTime Boundary { get; set; }
    public void Block(string reason)
    {
        if (!Blockers.Contains(reason)) Blockers.Add(reason);
    }
}

public interface ICascadeService
{
    Task<Catalog> ListAsync(Target? root);
    Task<CascadePlan> PreviewAsync(CascadeRequest request);
    Task<long> ConfirmAsync(CascadeRequest request, string stamp, string reason,
        bool confirmed, ClaimsPrincipal user);
}

public sealed class CascadeConflictException : Exception;

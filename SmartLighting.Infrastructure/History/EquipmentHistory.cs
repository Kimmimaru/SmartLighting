using Microsoft.EntityFrameworkCore;
using SmartLighting.Domain.Entities;
using SmartLighting.Infrastructure.Data;

namespace SmartLighting.Infrastructure.History;

public sealed record EquipmentPoint(int DeviceId, DateTime At);
public sealed record EquipmentLocation(string Historical, string Current, int? CurrentLampId, string Code,
    string CurrentDevice, string HistoricalDevice, string? Replacement);

public sealed record Site(int CityId,string City,int? StreetId,string? Street,int ZoneId,string Zone,
    int? GroupId,string? Group)
{
    public IEnumerable<NameKey> Keys()
    {
        yield return new("City",CityId);
        if (StreetId != null) yield return new("Street",StreetId.Value);
        yield return new("Zone",ZoneId);
        if (GroupId != null) yield return new("LightingGroup",GroupId.Value);
    }

    public string Caption(HistoryNames? names = null, DateTime first = default, DateTime? last = null)
    {
        string Text(string type, int id, string? current) => names == null ? current ?? "—" :
            names.Range(new(type,id),first,last ?? first);
        var parts = new List<string> { $"Місто №{CityId} · {Text("City",CityId,City)}" };
        if (StreetId is int street) parts.Add($"Вулиця №{street} · {Text("Street",street,Street)}");
        parts.Add($"Ділянка №{ZoneId} · {Text("Zone",ZoneId,Zone)}");
        if (GroupId is int group) parts.Add($"Група №{group} · {Text("LightingGroup",group,Group)}");
        else parts.Add("Без групи");
        return string.Join(" / ",parts);
    }
}

public static class EquipmentHistory
{
    // Наступник є окремим пристроєм. Жоден його показ чи період не належить попереднику.
    public static async Task<Dictionary<int,string>> Replacements(this SmartLightingDbContext db,int[] deviceIds)
    {
        if (deviceIds.Length == 0) return [];
        var ids = deviceIds.Select(x=>x.ToString()).ToArray();
        var rows = await db.Database.SqlQueryRaw<Replacement>("""
            SELECT a.AuditId, TRY_CONVERT(int,a.EntityId) AS PreviousId, a.EntityId,
                   TRY_CONVERT(int,JSON_VALUE(a.NewValues,'$.NewDevice.DeviceId')) AS NextId,
                   JSON_VALUE(a.NewValues,'$.NewDevice.DeviceCode') AS NextCode
            FROM dbo.AuditLogs a
            WHERE a.Result='Success' AND a.EntityType='Device'
              AND a.Action IN ('ControllerReplaced','SensorReplaced','LuminaireReplaced')
              AND TRY_CONVERT(int,JSON_VALUE(a.NewValues,'$.OldDevice.DeviceId'))=TRY_CONVERT(int,a.EntityId)
            """).Where(r=>ids.Contains(r.EntityId) && r.NextId!=null && r.PreviousId!=r.NextId).ToListAsync();
        return rows.GroupBy(r=>r.PreviousId).ToDictionary(g=>g.Key,g=>string.Join(" · ",g.OrderBy(r=>r.AuditId)
            .Select(r=>$"Заміна за аудитом №{r.AuditId} — {r.NextCode} (№{r.NextId})")));
    }

    private sealed class Replacement
    {
        public long AuditId { get; set; }
        public int PreviousId { get; set; }
        public string EntityId { get; set; } = "";
        public int? NextId { get; set; }
        public string? NextCode { get; set; }
    }

    private sealed record Link(long Id,int Lamp,string Code,int Controller,string ControllerCode,
        Site Site,string? Hint,decimal Latitude,decimal Longitude,DateTime From,DateTime? To);

    public static bool Covers(DateTime from,DateTime? to,DateTime at) => from <= at && (!to.HasValue || at < to);

    public static async Task<Dictionary<EquipmentPoint,EquipmentLocation>> Locations(
        this SmartLightingDbContext db, IEnumerable<EquipmentPoint> points)
    {
        var events = points.Distinct().ToArray();
        if (events.Length == 0) return [];
        var now = DateTime.UtcNow;
        var first = events.Min(x => x.At);
        var ids = events.Select(x => x.DeviceId).Distinct().ToArray();
        var devices = await db.Devices.AsNoTracking().Where(x => ids.Contains(x.DeviceId))
            .Select(x => new { x.DeviceId,x.DeviceCode,x.Name,x.DeviceType,x.IsActive }).ToDictionaryAsync(x => x.DeviceId);
        var replacements = await db.Replacements(ids);
        var sensors = await db.SensorAssignments.AsNoTracking().Where(x => ids.Contains(x.SensorId) &&
            x.ValidFrom <= now && (x.ValidTo == null || x.ValidTo > first))
            .Select(x => new { x.SensorAssignmentId,x.SensorId,x.LuminaireId,x.ValidFrom,x.ValidTo }).ToListAsync();
        var lamps = devices.Values.Where(x => x.DeviceType == 2).Select(x => x.DeviceId)
            .Concat(sensors.Select(x => x.LuminaireId)).Distinct().ToArray();
        var links = lamps.Length == 0 ? new List<Link>() : await db.LuminaireAssignments.AsNoTracking()
            .Where(x => lamps.Contains(x.LuminaireId) && x.ValidFrom <= now && (x.ValidTo == null || x.ValidTo > first))
            .Select(a => new Link(a.AssignmentId,a.LuminaireId,a.Luminaire.Device.DeviceCode,
                a.ControllerId,a.Controller.Device.DeviceCode,
                new Site(a.Zone.CityId,a.Zone.City.Name,a.Zone.StreetId,a.Zone.Street == null ? null : a.Zone.Street.Name,
                    a.ZoneId,a.Zone.Name,a.GroupId,a.LightingGroup == null ? null : a.LightingGroup.Name),
                a.AddressHint,a.Latitude,a.Longitude,a.ValidFrom,a.ValidTo)).ToListAsync();
        var names = await HistoryNames.Load(db,links.SelectMany(l => l.Site.Keys())
            .Concat(ids.Select(id => new NameKey("Device",id))));
        EquipmentLocation Resolve(EquipmentPoint e)
        {
            var device = devices[e.DeviceId];
            (string Text,int? Lamp) Place(DateTime at,bool current)
            {
                if (device.DeviceType == 1) return ("Окрему адресу контролера не зафіксовано",null);
                if (current && device.IsActive != true) return ("Пристрій деактивовано. Чинного місця немає",null);
                int lamp = device.DeviceId;
                string sensor = "";
                if (device.DeviceType == 3)
                {
                    var matches = sensors.Where(s => s.SensorId == device.DeviceId && Covers(s.ValidFrom,s.ValidTo,at)).ToList();
                    if (matches.Count != 1) return (current ? "Немає однозначної чинної прив’язки датчика" :
                        "Прив’язку датчика на дату не встановлено",null);
                    lamp = matches[0].LuminaireId;
                    sensor = $"Прив’язка датчика №{matches[0].SensorAssignmentId} · ";
                }
                var periods = links.Where(l => l.Lamp == lamp && Covers(l.From,l.To,at)).ToList();
                if (periods.Count != 1) return (sensor + $"Світильник №{lamp} · " + (current ?
                    "чинне місце не визначено" : "місце на дату невідоме"),null);
                var l = periods[0];
                return (sensor + $"{l.Code} (№{lamp}) · конфігурація №{l.Id} · {l.ControllerCode} (№{l.Controller}) · " +
                    l.Site.Caption(current ? null : names,at) + " · " +
                    (string.IsNullOrWhiteSpace(l.Hint) ? "Без орієнтира" : l.Hint) +
                    FormattableString.Invariant($" · {l.Latitude:F6}, {l.Longitude:F6}"),lamp);
            }
            var live = Place(now,true);
            return new(Place(e.At,false).Text,live.Text,live.Lamp,device.DeviceCode,device.Name,
                names.At(new("Device",e.DeviceId),e.At) ?? HistoryNames.Unknown,replacements.GetValueOrDefault(e.DeviceId));
        }
        return events.ToDictionary(x => x,Resolve);
    }
}

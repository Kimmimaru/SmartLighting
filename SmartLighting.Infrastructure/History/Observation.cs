using Microsoft.EntityFrameworkCore;
using SmartLighting.Domain.Entities;
using SmartLighting.Infrastructure.Data;
using SmartLighting.Infrastructure.Repairs;

namespace SmartLighting.Infrastructure.History;

public static class Observation
{
    // Спільна транзакція з відкриттям періоду або першим кадром імпортованої конфігурації.
    public static async Task ObserveScene(this SmartLightingDbContext db, DateTime at,
        IEnumerable<LuminaireAssignment> links, IEnumerable<SensorAssignment> sensors)
    {
        if (!links.Any() && !sensors.Any()) return;
        var names = new Dictionary<NameKey,string>();
        var zoneIds = links.Select(a => a.ZoneId).Distinct().ToArray();
        var groups = links.Where(a => a.GroupId.HasValue).Select(a => a.GroupId!.Value).Distinct().ToArray();
        var versions = links.Select(a => a.EffectiveProfileVersionId).Distinct().ToArray();
        var devices = links.SelectMany(a => new[] { a.LuminaireId,a.ControllerId })
            .Concat(sensors.SelectMany(s => new[] { s.SensorId,s.LuminaireId })).Distinct().ToArray();
        if (zoneIds.Length != 0)
        foreach (var z in await db.Zones.Where(z => zoneIds.Contains(z.ZoneId))
            .Select(z => new { z.ZoneId,z.Name,z.CityId,City = z.City.Name,z.StreetId,
                Street = z.Street == null ? null : z.Street.Name }).ToListAsync())
        {
            names[new("Zone",z.ZoneId)] = z.Name;
            names[new("City",z.CityId)] = z.City;
            if (z.StreetId is int id && z.Street != null) names[new("Street",id)] = z.Street;
        }
        if (groups.Length != 0)
            foreach (var g in await db.LightingGroups.Where(g => groups.Contains(g.GroupId))
                .Select(g => new {g.GroupId,g.Name}).ToListAsync())
                names[new("LightingGroup",g.GroupId)] = g.Name;
        if (versions.Length != 0)
            foreach (var p in await db.LightingProfileVersions.Where(v => versions.Contains(v.ProfileVersionId))
                .Select(v => new {v.ProfileId,v.Profile.Name}).ToListAsync())
                names[new("LightingProfile",p.ProfileId)] = p.Name;
        foreach (var d in await db.Devices.Where(d => devices.Contains(d.DeviceId))
            .Select(d => new {d.DeviceId,d.Name}).ToListAsync())
            names[new("Device",d.DeviceId)] = d.Name;
        await HistoryNames.Observe(db,at,names);
    }

    public static async Task ObserveStaff(this SmartLightingDbContext db, DateTime at, params Guid[] ids)
    {
        var people = await db.Staff().Where(p => ids.Contains(p.Id))
            .Select(p => new {p.Id,p.FullName}).ToListAsync();
        await HistoryNames.Observe(db,at,people.ToDictionary(p => NameKey.Person(p.Id),p => p.FullName));
    }
}

using Microsoft.EntityFrameworkCore;
using SmartLighting.Application.Cascades;
using SmartLighting.Domain.Entities;
using SmartLighting.Infrastructure.Data;
using SmartLighting.Infrastructure.History;

namespace SmartLighting.Infrastructure.Cascades;

internal sealed class CascadeWriter(SmartLightingDbContext db, CascadePlan plan)
{
    private readonly DateTime at = plan.Boundary;
    internal LinkPair[] LampMap { get; private set; } = [];
    internal LinkPair[] SensorMap { get; private set; } = [];

    private static void Expect(int count, int expected)
    {
        if (count != expected) throw new CascadeConflictException();
    }

    internal async Task CloseAsync()
    {
        var sa = plan.Sensors.Select(s => s.Id).ToArray();
        var la = plan.Lamps.Select(l => l.Id).ToArray();
        if (sa.Length > 0)
            Expect(await db.SensorAssignments.Where(s => sa.Contains(s.SensorAssignmentId) &&
                s.ValidTo == null && s.ValidFrom < at).ExecuteUpdateAsync(u =>
                    u.SetProperty(s => s.ValidTo, at)), sa.Length);
        if (la.Length > 0)
            Expect(await db.LuminaireAssignments.Where(l => la.Contains(l.AssignmentId) &&
                l.ValidTo == null && l.ValidFrom < at).ExecuteUpdateAsync(u =>
                    u.SetProperty(l => l.ValidTo, at)), la.Length);
    }

    internal async Task SetActivityAsync(Transition[] changes)
    {
        bool active = plan.Request.Restore;
        string[] order = ["City", "Street", "Zone", "Group", "Controller", "Luminaire", "Sensor"];
        if (!active) Array.Reverse(order);
        foreach (var kind in order)
        {
            var ids = changes.Where(c => c.Before.Key.Kind == kind).Select(c => c.Before.Key.Id).ToArray();
            if (ids.Length == 0) continue;
            if (kind == "Controller" && !active)
                Expect(await db.Controllers.Where(c => ids.Contains(c.DeviceId))
                    .ExecuteUpdateAsync(u => u.SetProperty(c => c.CredentialRevokedAt,
                        c => c.CredentialRevokedAt ?? at)), ids.Length);

            int count = kind switch
            {
                "City" => await db.Cities.Where(x => ids.Contains(x.CityId) && x.IsActive != active)
                    .ExecuteUpdateAsync(u => u.SetProperty(x => x.IsActive, active)),
                "Street" => await db.Streets.Where(x => ids.Contains(x.StreetId) && x.IsActive != active)
                    .ExecuteUpdateAsync(u => u.SetProperty(x => x.IsActive, active)),
                "Zone" => await db.Zones.Where(x => ids.Contains(x.ZoneId) && x.IsActive != active)
                    .ExecuteUpdateAsync(u => u.SetProperty(x => x.IsActive, active)),
                "Group" => await db.LightingGroups.Where(x => ids.Contains(x.GroupId) && x.IsActive != active)
                    .ExecuteUpdateAsync(u => u.SetProperty(x => x.IsActive, active)),
                _ => await db.Devices.Where(d => ids.Contains(d.DeviceId) && (d.DeactivatedAt != null) == active)
                    .ExecuteUpdateAsync(u => u.SetProperty(d => d.DeactivatedAt, active ? (DateTime?)null : at))
            };
            Expect(count, ids.Length);
        }
    }

    internal async Task CreateAsync(Guid author)
    {
        var settings = plan.Settings.ToDictionary(x => x.OldId);
        var lamps = plan.Lamps.Select(l => new LuminaireAssignment
        {
            LuminaireId = l.Lamp, ControllerId = l.Controller, ZoneId = l.Zone, GroupId = l.Group,
            IndividualProfileId = l.Individual, EffectiveProfileVersionId = settings[l.Id].Version,
            RatedPowerAtAssignmentW = settings[l.Id].Power, Latitude = l.Latitude, Longitude = l.Longitude,
            LocationSource = l.LocationSource, AddressHint = l.Address, ValidFrom = at, AssignedByUserId = author
        }).ToArray();
        db.LuminaireAssignments.AddRange(lamps);
        await db.SaveChangesAsync();
        LampMap = plan.Lamps.Zip(lamps, (old, next) => new LinkPair(old.Id, next.AssignmentId)).ToArray();

        var sensors = plan.Sensors.Select(s => new SensorAssignment
        {
            SensorId = s.Sensor, LuminaireId = s.Lamp, ValidFrom = at, AssignedByUserId = author
        }).ToArray();
        await db.ObserveScene(at,lamps,sensors);
        db.SensorAssignments.AddRange(sensors);
        await db.SaveChangesAsync();
        SensorMap = plan.Sensors.Zip(sensors, (old, next) => new LinkPair(old.Id, next.SensorAssignmentId)).ToArray();
    }
}

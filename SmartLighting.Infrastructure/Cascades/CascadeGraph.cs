using Microsoft.EntityFrameworkCore;
using SmartLighting.Application.Cascades;
using SmartLighting.Infrastructure.Data;

namespace SmartLighting.Infrastructure.Cascades;

internal sealed class CascadeGraph(CascadePlan plan, Dictionary<Target, Item> items,
    List<LampLink> lamps, List<SensorLink> sensors)
{
    private readonly HashSet<Target> visited = [];
    private readonly HashSet<Target> changed = [];
    private readonly HashSet<Target> related = [];
    private readonly Target root = plan.Request.Root;
    private readonly DateTime at = plan.Boundary;

    internal static async Task<Dictionary<Target, Item>> ItemsAsync(SmartLightingDbContext db)
    {
        var items = new List<Item>();
        foreach (var c in await db.Cities.AsNoTracking().ToListAsync())
            items.Add(new(new("City", c.CityId), c.Name, c.IsActive));
        foreach (var s in await db.Streets.AsNoTracking().ToListAsync())
            items.Add(new(new("Street", s.StreetId), s.Name, s.IsActive, new("City", s.CityId)));
        foreach (var z in await db.Zones.AsNoTracking().ToListAsync())
            items.Add(new(new("Zone", z.ZoneId), z.Name, z.IsActive,
                z.StreetId is int street ? new("Street", street) : new("City", z.CityId), z.CityId));
        foreach (var g in await db.LightingGroups.AsNoTracking().ToListAsync())
            items.Add(new(new("Group", g.GroupId), g.Name, g.IsActive, new("Zone", g.ZoneId), ProfileId: g.ProfileId));

        // Не завантажуємо секрет контролера навіть для розрахунку stamp.
        var devices = await db.Devices.Supported().AsNoTracking().Select(d => new
        {
            d.DeviceId, d.DeviceType, d.Name, d.DeviceCode, d.IsSimulated, d.DeactivatedAt, d.RegisteredAt,
            HasController = d.Controllers.Any(), HasSensor = d.Sensors.Any(),
            Revoked = d.Controllers.Select(c => c.CredentialRevokedAt).FirstOrDefault(),
            Power = d.Luminaires.Select(l => (decimal?)l.RatedPowerW).FirstOrDefault()
        }).ToListAsync();
        foreach (var d in devices)
        {
            string kind = d.DeviceType switch
            {
                1 when d.HasController => "Controller", 2 when d.Power != null => "Luminaire",
                3 when d.HasSensor => "Sensor", _ => "Invalid"
            };
            if (kind != "Invalid")
                items.Add(new(new(kind, d.DeviceId), $"{d.DeviceCode} — {d.Name}", d.DeactivatedAt == null,
                    Simulated: d.IsSimulated, InactiveSince: d.DeactivatedAt, RevokedAt: d.Revoked,
                    Power: d.Power, RegisteredAt: d.RegisteredAt));
        }
        return items.OrderBy(i => i.Key.Kind, StringComparer.Ordinal).ThenBy(i => i.Key.Id)
            .ToDictionary(i => i.Key);
    }

    internal void Deactivate()
    {
        var children = items.Values.Where(x => x.Parent != null).ToLookup(x => x.Parent!.Value);
        void Visit(Target key, Target? parent)
        {
            if (!visited.Add(key)) return;
            if (!items.TryGetValue(key, out var item))
            {
                plan.Block($"{key}: немає запису або підтипу.");
                return;
            }
            plan.Tree.Add(new(item, parent, item.Active, 0));
            if (item.Active) changed.Add(key);
            else if (key == root || key.IsDevice)
                plan.Block($"{key} уже неактивний" + (parent == null ? "." : ", але має незакриту прив’язку."));
            if (item.Active && parent is Target owner && !changed.Contains(owner))
                plan.Block($"{key}: неактивний батьківський об’єкт {owner}.");
            if (item.RegisteredAt > at) plan.Block($"{key}: час реєстрації ще не настав.");
            foreach (var child in children[key]) Visit(child.Key, key);
        }
        Visit(root, null);
        // Спочатку визначаємо світильники, потім усі їхні незавершені періоди,
        // навіть якщо майбутня конфігурація вже належить іншому кореню.
        var pending = lamps.Where(l => l.To == null || l.To > at).ToList();
        foreach (var l in pending.OrderBy(l => l.From).ThenBy(l => l.Id))
        {
            Target? parent = root.Kind == "Controller" && l.Controller == root.Id ? root :
                l.Group is int g && visited.Contains(new("Group", g)) ? new("Group", g) :
                visited.Contains(new("Zone", l.Zone)) ? new("Zone", l.Zone) : null;
            if (parent != null) Visit(new("Luminaire", l.Lamp), parent);
        }
        foreach (var l in pending.Where(l => visited.Contains(new("Luminaire", l.Lamp))))
        {
            plan.Lamps.Add(l);
            CheckPeriod($"Прив’язка світильника №{l.Id}", l.From, l.To);
            CheckLamp(l);
        }
        var open = sensors.Where(s => s.To == null || s.To > at).ToList();
        foreach (var s in open.Where(s => visited.Contains(new("Luminaire", s.Lamp))))
            if (!items.ContainsKey(new("Sensor", s.Sensor)))
                plan.Block($"Прив’язка №{s.Id}: перевірте й архівуйте непідтримуваний датчик перед деактивацією.");
            else Visit(new("Sensor", s.Sensor), new("Luminaire", s.Lamp));
        foreach (var s in open.Where(s => visited.Contains(new("Sensor", s.Sensor))))
        {
            plan.Sensors.Add(s);
            CheckPeriod($"Прив’язка датчика №{s.Id}", s.From, s.To);
            CheckSensor(s);
        }
    }

    private void CheckPeriod(string label, DateTime from, DateTime? to)
    {
        if (from > at) plan.Block($"{label}: майбутнє призначення.");
        if (from == at) plan.Block($"{label}: період став би порожнім.");
        if (to != null) plan.Block($"{label}: кінець періоду вже визначено.");
    }

    internal void Restore(CascadeEvent source)
    {
        foreach (var c in source.Changes) changed.Add(c.After.Key);
        foreach (var old in source.Lamps)
        {
            var link = old with { To = source.At };
            if (!lamps.Contains(link)) plan.Block($"Не збігається закрита конфігурація №{old.Id}.");
            plan.Lamps.Add(link);
        }
        foreach (var old in source.Sensors)
        {
            var link = old with { To = source.At };
            if (!sensors.Contains(link)) plan.Block($"Не збігається закрита прив’язка датчика №{old.Id}.");
            plan.Sensors.Add(link);
        }
        foreach (var change in source.Changes)
        {
            var old = change.After;
            var key = old.Key;
            var now = items.GetValueOrDefault(key);
            if (now == null) plan.Block($"{key} видалено або відсутній. Часткове відновлення заборонено.");
            if (now == null || now.Active || now.InactiveSince != old.InactiveSince ||
                now.RevokedAt != old.RevokedAt || now.Parent != old.Parent || now.CityId != old.CityId ||
                now.Simulated != old.Simulated || now.RegisteredAt != old.RegisteredAt)
                plan.Block($"{key}: стан або належність не відповідає операції №{plan.Request.SourceId}.");
            var parent = old.Parent;
            if (key.Kind == "Luminaire" && plan.Lamps.FirstOrDefault(l => l.Lamp == key.Id) is { } l)
                parent = root.Kind == "Controller" ? new("Controller", l.Controller) :
                    l.Group is int g && changed.Contains(new("Group", g)) ? new("Group", g) : new("Zone", l.Zone);
            if (key.Kind == "Sensor" && plan.Sensors.FirstOrDefault(s => s.Sensor == key.Id) is { } s)
                parent = new("Luminaire", s.Lamp);
            if (key != root && (parent == null || !changed.Contains(parent.Value)))
                plan.Block($"{key}: відсутній учасник вихідного дерева.");
            plan.Tree.Add(new(now ?? old, key == root ? null : parent, true, 0));
            if (!key.IsDevice) Require(key);
        }

        // Закриття пізнішого альтернативного періоду не повертає стару конфігурацію.
        foreach (var l in lamps.Where(l => l.To == null || l.To > source.At))
            if (changed.Contains(new("Luminaire", l.Lamp)) || changed.Contains(new("Controller", l.Controller)) ||
                changed.Contains(new("Zone", l.Zone)) || l.Group is int g && changed.Contains(new("Group", g)))
                plan.Block($"Стороння або пізніша конфігурація №{l.Id}, світильник №{l.Lamp}.");
        foreach (var s in sensors.Where(s => s.To == null || s.To > source.At))
            if (changed.Contains(new("Sensor", s.Sensor)) || changed.Contains(new("Luminaire", s.Lamp)))
                plan.Block($"Стороння або пізніша прив’язка №{s.Id}, датчик №{s.Sensor}.");
        foreach (var l in plan.Lamps) CheckLamp(l);
        foreach (var s in plan.Sensors) CheckSensor(s);
        if (root.Kind == "Controller" && plan.Lamps.Any(l => l.Controller != root.Id) ||
            root.Kind != "Sensor" && plan.Sensors.Any(s => !changed.Contains(new("Luminaire", s.Lamp))))
            plan.Block("Кінцеві точки прив’язок не відповідають вибраному об’єкту операції.");
    }

    private Item? Require(Target key)
    {
        if (!items.TryGetValue(key, out var item))
        {
            plan.Block($"{key}: запис не знайдено.");
            return null;
        }
        if (!changed.Contains(key))
        {
            if (!visited.Contains(key) && related.Add(key)) plan.Related.Add(item);
            if (!item.Active) plan.Block($"{key}: потрібний об’єкт неактивний.");
        }
        if (item.Parent is Target parent)
        {
            var p = Require(parent);
            if (key.Kind == "Zone" && parent.Kind == "Street" && p?.Parent?.Id != item.CityId)
                plan.Block($"{key}: вулиця належить іншому місту.");
        }
        return item;
    }

    private void CheckLamp(LampLink l)
    {
        var lamp = Require(new("Luminaire", l.Lamp));
        var ctrl = Require(new("Controller", l.Controller));
        Require(new("Zone", l.Zone));
        if (l.Group is int g && Require(new("Group", g))?.Parent != new Target("Zone", l.Zone))
            plan.Block($"Група №{g} не належить ділянці №{l.Zone}.");
        if (!plan.Request.Restore) return;
        if (ctrl?.RevokedAt != null && !changed.Contains(ctrl.Key))
            plan.Block($"Зовнішній контролер №{l.Controller}: облікові дані відкликано.");
        if (lamp?.Simulated != ctrl?.Simulated || lamp?.Simulated == false && l.LocationSource == "Simulated")
            plan.Block($"Конфігурація №{l.Id}: несумісне реальне й віртуальне обладнання або координати.");
    }

    private void CheckSensor(SensorLink s)
    {
        var lamp = Require(new("Luminaire", s.Lamp));
        var sensor = Require(new("Sensor", s.Sensor));
        if (!plan.Request.Restore) return;
        if (sensor?.Simulated != lamp?.Simulated)
            plan.Block($"Датчик №{s.Sensor} несумісний зі світильником №{s.Lamp}.");
        if (plan.Lamps.Any(l => l.Lamp == s.Lamp)) return;
        var current = lamps.Where(l => l.Lamp == s.Lamp && (l.To == null || l.To > at)).ToList();
        if (current.Count != 1 || current[0].From > at || current[0].To != null ||
            changed.Contains(new("Luminaire", s.Lamp)))
        {
            plan.Block($"Світильник №{s.Lamp}: немає однієї доступної конфігурації без запланованих змін.");
            return;
        }
        plan.ExternalConfigurations.Add(current[0]);
        CheckLamp(current[0]);
    }
}

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Application.Cascades;
using SmartLighting.Domain.Entities;
using SmartLighting.Infrastructure.Data;

namespace SmartLighting.Infrastructure.Cascades;

internal record Transition(Item Before, Item After);
internal record LinkPair(long ClosedId, long NewId);
internal record CascadeEvent(int Version, Target Root, DateTime At, long? SourceId,
    Transition[] Changes, LampLink[] Lamps, SensorLink[] Sensors,
    LinkPair[] LampMap, LinkPair[] SensorMap, NewSettings[] Settings)
{
    // Другий знімок дає змогу виявити втрату навіть цілого піддерева у NewValues.
    public object BeforeSnapshot() => new
    {
        Version, Root, At, SourceId, Items = Changes.Select(c => c.Before), Lamps, Sensors
    };
}

internal sealed class CascadeHistory(SmartLightingDbContext db)
{
    internal const string Deactivation = "CascadeDeactivated";
    internal const string Restoration = "CascadeRestored";

    internal static CascadeEvent? Parse(AuditLog row)
    {
        if (row.NewValues == null || row.ActorType != "User" || row.UserId == null ||
            row.Result != "Success" || string.IsNullOrWhiteSpace(row.Reason)) return null;
        try
        {
            var e = JsonSerializer.Deserialize<CascadeEvent>(row.NewValues);
            if (e == null || e.Version != 1 || !e.Root.Valid ||
                row.EntityType != e.Root.Kind || row.EntityId != e.Root.Id.ToString() ||
                e.At != row.CreatedAt || e.At.Kind != DateTimeKind.Utc ||
                e.Changes == null || e.Lamps == null || e.Sensors == null ||
                e.LampMap == null || e.SensorMap == null || e.Settings == null ||
                e.Changes.Any(c => c?.Before == null || c.After == null) ||
                e.Lamps.Any(x => x == null) || e.Sensors.Any(x => x == null) ||
                JsonSerializer.Serialize(e) != row.NewValues ||
                JsonSerializer.Serialize(e.BeforeSnapshot()) != row.PreviousValues) return null;

            bool restore = row.Action == Restoration;
            if (restore ? e.SourceId is not > 0 || e.SourceId >= row.AuditId :
                row.Action != Deactivation || e.SourceId != null || e.LampMap.Length != 0 ||
                e.SensorMap.Length != 0 || e.Settings.Length != 0) return null;

            var keys = new HashSet<Target>();
            foreach (var c in e.Changes)
            {
                var b = c.Before;
                if (!b.Key.Valid || !keys.Add(b.Key) || b.Active != !restore ||
                    c.After != Change(b, restore, e.At)) return null;
            }
            if (!keys.Contains(e.Root) || e.Lamps.Select(l => l.Lamp).Distinct().Count() != e.Lamps.Length ||
                e.Sensors.Select(s => s.Sensor).Distinct().Count() != e.Sensors.Length ||
                e.Lamps.Any(l => !keys.Contains(new("Luminaire", l.Lamp)) || l.Id <= 0 || l.From >= e.At ||
                    (!restore && l.To != null)) ||
                e.Sensors.Any(s => !keys.Contains(new("Sensor", s.Sensor)) || s.Id <= 0 || s.From >= e.At ||
                    (!restore && s.To != null))) return null;
            return e;
        }
        catch (JsonException) { return null; }
    }

    internal static Item Change(Item item, bool restore, DateTime at) => item with
    {
        Active = restore,
        InactiveSince = !restore && item.Key.IsDevice ? at : null,
        RevokedAt = !restore && item.Key.Kind == "Controller" ? item.RevokedAt ?? at : item.RevokedAt
    };

    internal static bool LegacyTransition(AuditLog row, Target key, bool activate, DateTime? off = null, DateTime? registered = null)
    {
        if (row.ActorType!="User" || row.UserId==null || row.Result!="Success" ||
            row.EntityId!=key.Id.ToString() || row.EntityType!=(key.IsDevice?"Device":key.Kind=="Group"?"LightingGroup":key.Kind)
            || row.Action!=(key.IsDevice?"Device":"Territory")+(activate?"Activated":"Deactivated")) return false;
        try
        {
            using var before = JsonDocument.Parse(row.PreviousValues ?? "");
            using var after = JsonDocument.Parse(row.NewValues ?? "");
            var b=before.RootElement;
            var a=after.RootElement;
            var id=key.IsDevice?"DeviceId":key.Kind+"Id";
            if (b.GetProperty(id).GetInt32()!=key.Id || a.GetProperty(id).GetInt32()!=key.Id ||
                b.GetProperty("IsActive").GetBoolean()==activate || a.GetProperty("IsActive").GetBoolean()!=activate)
                return false;
            if (!key.IsDevice) return true;
            var inactive=activate?b:a;
            var active=activate?a:b;
            var ended=inactive.GetProperty("DeactivatedAt").GetDateTime();
            return active.GetProperty("DeactivatedAt").ValueKind==JsonValueKind.Null &&
                (off==null || off==ended) && ended<=row.CreatedAt.AddSeconds(1) &&
                b.GetProperty("RegisteredAt").GetDateTime()==registered &&
                a.GetProperty("RegisteredAt").GetDateTime()==registered;
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        { return false; }
    }

    internal static DateTime? ReplacedAt(AuditLog row,Target key)
    {
        try
        {
            using var doc=JsonDocument.Parse(row.NewValues??"");
            var old=doc.RootElement.GetProperty("OldDevice");
            if(row.Action!=key.Kind+"Replaced" || row.ActorType!="User" || row.UserId==null ||
               old.GetProperty("DeviceId").GetInt32()!=key.Id ||
               doc.RootElement.GetProperty("NewDevice").GetProperty("DeviceId").GetInt32()==key.Id) return null;
            return old.GetProperty("DeactivatedAt").GetDateTime();
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        { return null; }
    }

    // Участь визначається за змінами, а не за назвою, прив’язкою або сусіднім ID.
    internal async Task<List<Source>> SourcesAsync(Target key)
    {
        var result=new List<Source>();
        var removed=new HashSet<long>();
        var rows=await db.AuditLogs.AsNoTracking().Where(a=>a.Result=="Success" &&
            (a.Action==Deactivation || a.Action=="DeviceDeactivated" || a.Action=="TerritoryDeactivated" ||
             a.Action=="PermanentlyDeleted")).OrderByDescending(a=>a.AuditId).ToListAsync();
        foreach(var row in rows)
        {
            if(row.Action=="PermanentlyDeleted")
            {
                removed.UnionWith(RemovalService.Affected(row));
                continue;
            }
            if(row.Action==Deactivation)
            {
                var e=Parse(row);
                if(e?.Changes.Any(x=>x.Before.Key==key)==true)
                    result.Add(new(row.AuditId,row.CreatedAt,e.Root,removed.Contains(row.AuditId)));
            }
            else if(row.EntityId==key.Id.ToString() &&
                row.EntityType==(key.IsDevice?"Device":key.Kind=="Group"?"LightingGroup":key.Kind))
                result.Add(new(row.AuditId,row.CreatedAt,key,removed.Contains(row.AuditId)));
        }
        return result;
    }

    internal async Task<CascadeEvent?> LoadAsync(CascadePlan plan, Item current)
    {
        var request = plan.Request;
        var row = await db.AuditLogs.AsNoTracking().SingleOrDefaultAsync(a => a.AuditId == request.SourceId);
        var e = row?.Action == Deactivation ? Parse(row) : null;
        if (row!=null && !current.Active && LegacyTransition(row, current.Key, false, current.InactiveSince, current.RegisteredAt))
        {
            var before=current with { Active=true, InactiveSince=null };
            e=new CascadeEvent(1,current.Key,DateTime.SpecifyKind(row.CreatedAt,DateTimeKind.Utc),null,
                [new(before,current)],[],[],[],[],[]);
        }
        if (e == null || e.Root != request.Root)
        {
            plan.Block("Не підтверджено формат, склад або вибраний об’єкт вихідної успішної деактивації.");
            return null;
        }
        plan.SourceTime = e.At;
        if (e.At >= plan.Boundary) plan.Block("Межа відновлення має бути пізнішою за деактивацію.");
        return e;
    }

    // Порядок AuditId розрізняє події навіть з однаковим datetime2(3).
    internal async Task CheckAsync(CascadePlan plan)
    {
        var latest = new Dictionary<Target, long>();
        var targets = plan.Tree.Where(n => n.Change).Select(n => n.Item.Key).ToHashSet();
        var replaced=new Dictionary<Target,AuditLog>();
        var returned=new Dictionary<Target,DateTime>();
        var deviceKeys = targets.Where(k => k.IsDevice).ToDictionary(k => k.Id);
        var source = plan.Request.SourceId;
        var actions = new[] { Deactivation, Restoration, "PermanentlyDeleted", "TerritoryActivated", "TerritoryDeactivated",
            "DeviceActivated", "DeviceDeactivated", "ControllerReplaced", "SensorReplaced", "LuminaireReplaced" };
        var events = db.AuditLogs.AsNoTracking().Where(a => a.Result == "Success" &&
            actions.Contains(a.Action) && (source == null || a.AuditId > source))
            .OrderBy(a => a.AuditId);
        await foreach (var row in events.AsAsyncEnumerable())
        {
            if (row.Action=="PermanentlyDeleted")
            {
                if(source.HasValue && RemovalService.Affected(row).Contains(source.Value))
                    plan.Block($"Частину складу видалено назавжди за операцією №{row.AuditId}. Відновити операцію неможливо.");
                continue;
            }
            if (row.Action is Deactivation or Restoration)
            {
                var e = Parse(row);
                if (e == null)
                {
                    if (source != null)
                        plan.Block($"Неможливо перевірити склад пізнішої операції №{row.AuditId}.");
                    continue;
                }
                if (source != null && e.SourceId == source)
                    plan.Block($"Операцію вже відновлено записом №{row.AuditId}.");
                foreach (var change in e.Changes)
                    if (targets.Contains(change.Before.Key)) latest[change.Before.Key] = row.AuditId;
            }
            else if (int.TryParse(row.EntityId, out int id))
            {
                var key = row.EntityType switch
                {
                    "Device" => deviceKeys.GetValueOrDefault(id),
                    "LightingGroup" => new Target("Group", id),
                    _ => new Target(row.EntityType ?? "", id)
                };
                if (!targets.Contains(key)) continue;
                latest[key] = row.AuditId;
                if (row.Action.EndsWith("Replaced", StringComparison.Ordinal))
                {
                    replaced[key]=row;
                    returned.Remove(key);
                }
                else if (source==null && row.Action=="DeviceActivated" && replaced.TryGetValue(key,out var prior))
                {
                    var device=plan.Tree.Single(x=>x.Item.Key==key).Item;
                    if (ReplacedAt(prior,key) is DateTime off && prior.CreatedAt<=row.CreatedAt &&
                        LegacyTransition(row,key,true,off,device.RegisteredAt))
                    {
                        replaced.Remove(key);
                        returned[key]=row.CreatedAt;
                    }
                }
            }
        }
        foreach(var (key,row) in replaced)
            plan.Block($"{key} замінено в операції №{row.AuditId}. Для цього складу немає підтвердженого повернення.");
        foreach(var (key,since) in returned)
            if(plan.Lamps.Any(l=>(key.Kind=="Luminaire" && l.Lamp==key.Id || key.Kind=="Controller" && l.Controller==key.Id) && l.From<since) ||
               plan.Sensors.Any(l=>(key.Kind=="Sensor" && l.Sensor==key.Id || key.Kind=="Luminaire" && l.Lamp==key.Id) && l.From<since))
                plan.Block($"{key} має прив’язку, що передує поверненню в експлуатацію.");
        for (int i = 0; i < plan.Tree.Count; i++)
        {
            var branch = plan.Tree[i];
            if (!latest.TryGetValue(branch.Item.Key, out long id)) continue;
            plan.Tree[i] = branch with { LastTransition = id };
            if (source != null)
                plan.Block($"{branch.Item.Key}: пізніша зміна активності або заміна, аудит №{id}.");
        }
    }
}

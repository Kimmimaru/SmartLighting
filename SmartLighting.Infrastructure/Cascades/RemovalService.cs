using System.Data;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SmartLighting.Application.Cascades;
using SmartLighting.Domain.Entities;
using SmartLighting.Infrastructure.Data;
using SmartLighting.Infrastructure.Identity;

namespace SmartLighting.Infrastructure.Cascades;

public record RemovalItem(string Kind,string Id,string Name);
public sealed class RemovalPlan(string kind,string id,Guid actor)
{
    public string Kind {get;}=kind;
    public string Id {get;}=id;
    public Guid Actor {get;}=actor;
    public List<RemovalItem> Items {get;}=[];
    public List<string> Kept {get;}=[];
    public List<string> Blockers {get;}=[];
    public List<Source> Operations {get;}=[];
    public string Stamp {get;internal set;}="";
    internal List<string> Versions {get;}=[];
    internal void Version(object value)=>Versions.Add(AdminGuard.Sign(value));
    internal void Block(string message) { if(!Blockers.Contains(message)) Blockers.Add(message); }
}

// SQL для Identity виконується через те саме з’єднання і транзакцію, що й доменний аудит.
public sealed class RemovalService(SmartLightingDbContext db, DomainAuditService audit)
{
    public static bool Valid(string kind,string id) => kind=="Employee"
        ? Guid.TryParseExact(id,"D",out var guid) && guid!=Guid.Empty
        : int.TryParse(id,out int n) && n.ToString()==id && new Target(kind,n).Valid;

    internal static long[] Affected(AuditLog row)
    {
        try
        {
            using var doc=JsonDocument.Parse(row.NewValues??"");
            return doc.RootElement.GetProperty("AffectedOperations").Deserialize<long[]>()??[];
        }
        catch(Exception ex) when(ex is JsonException or KeyNotFoundException or InvalidOperationException)
        { return []; }
    }

    public async Task<RemovalPlan> Preview(string kind,string id,ClaimsPrincipal user)
    {
        if(!Valid(kind,id)) throw new ArgumentException();
        var actor=await AdminGuard.Check(db,user,false);
        var p=new RemovalPlan(kind,id,actor);
        if(!await db.HasTasks() || !await db.HasOutbox())
        {
            p.Block("Не вдалося перевірити залежності та історичні записи. Перевірте схему бази даних.");
            return p;
        }
        if(kind=="Employee") await Employee(p,Guid.Parse(id));
        else
        {
            var key=new Target(kind,int.Parse(id));
            var items=await CascadeGraph.ItemsAsync(db);
            if(!items.TryGetValue(key,out var selected)) throw new KeyNotFoundException();
            if(key.IsDevice) await Device(p,selected);
            else await Territory(p,items,selected);
            await History(p);
        }
        await Schema(p);
        p.Blockers.Sort(StringComparer.Ordinal);
        p.Stamp=AdminGuard.Sign(new { Action="PermanentlyDeleted",Plan=p,p.Versions });
        return p;
    }

    private static void Add(RemovalPlan p,Item i)
    {
        p.Items.Add(new(i.Key.Kind,i.Key.Id.ToString(),i.Name));
        p.Version(i);
        if(i.Active) p.Block($"{i.Key} «{i.Name}» активний. Спочатку перевірте деактивацію.");
    }

    private async Task Territory(RemovalPlan p,Dictionary<Target,Item> items,Item root)
    {
        var ids=new HashSet<Target>{root.Key};
        foreach(var kind in new[]{"Street","Zone","Group"})
            foreach(var i in items.Values.Where(i=>i.Key.Kind==kind))
                if(i.Parent is Target parent && ids.Contains(parent) ||
                    kind=="Zone" && root.Key.Kind=="City" && i.CityId==root.Key.Id)
                    ids.Add(i.Key);
        foreach(var key in ids.OrderBy(k=>k==root.Key?0:1).ThenBy(k=>k.Kind,StringComparer.Ordinal).ThenBy(k=>k.Id))
        {
            var i=items[key];
            Add(p,i);
            if(i.Parent is Target parent)
            {
                if(!items.TryGetValue(parent,out var owner) ||
                    (key.Kind=="Zone" && (parent.Kind=="Street"?owner.Parent?.Id:owner.Key.Id)!=i.CityId))
                    p.Block($"Не підтверджено належність {key}. Перевірте територію.");
                else if(!ids.Contains(parent))
                {
                    p.Kept.Add($"{parent} «{owner.Name}» · {(owner.Active?"активний запис":"неактивний запис")}");
                    p.Version(owner);
                }
            }
            if(i.ProfileId!=null) p.Kept.Add($"Профіль №{i.ProfileId}");
        }
        int[] Of(string k)=>ids.Where(t=>t.Kind==k).Select(t=>t.Id).ToArray();
        var cities=Of("City"); var streets=Of("Street"); var zones=Of("Zone"); var groups=Of("Group");
        p.Version(await db.Cities.Where(x=>cities.Contains(x.CityId)).OrderBy(x=>x.CityId)
            .Select(x=>new{x.Region,x.CountryCode,x.TimeZoneId}).ToListAsync());
        p.Version(await db.Zones.Where(x=>zones.Contains(x.ZoneId)).OrderBy(x=>x.ZoneId)
            .Select(x=>new{x.Description,x.AddressHint,x.CenterLatitude,x.CenterLongitude}).ToListAsync());
        p.Version(await db.LightingGroups.Where(x=>groups.Contains(x.GroupId)).OrderBy(x=>x.GroupId)
            .Select(x=>x.Description).ToListAsync());
        await Links(p,db.LuminaireAssignments.Where(a=>zones.Contains(a.ZoneId) ||
            (a.GroupId.HasValue && groups.Contains(a.GroupId.Value))));
        await Operations(p,db.ControlOperations.Where(x=>x.TargetGroupId.HasValue && groups.Contains(x.TargetGroupId.Value)));
        p.Kept.Add("Обладнання, профілі та журнал аудиту");
    }

    private async Task Links(RemovalPlan p,IQueryable<LuminaireAssignment> q)
    {
        foreach(var a in await q.OrderBy(x=>x.AssignmentId).Select(x=>new{x.AssignmentId,x.ValidTo,x.LuminaireId}).Take(20).ToListAsync())
            p.Block($"Світильник №{a.LuminaireId} · {(a.ValidTo==null?"чинна":"закрита")} прив’язка №{a.AssignmentId}. Історію збережено.");
    }
    private async Task Operations(RemovalPlan p,IQueryable<ControlOperation> q)
    {
        foreach(var id in await q.OrderBy(x=>x.OperationId).Select(x=>x.OperationId).Take(20).ToListAsync())
            p.Block($"Існує операція керування №{id}.");
    }

    private async Task Device(RemovalPlan p,Item item)
    {
        Add(p,item);
        int id=item.Key.Id;
        p.Version(await db.Devices.Where(d=>d.DeviceId==id).Select(d=>new{d.Model,d.SerialNumber}).SingleAsync());
        if(item.Key.Kind=="Controller")
        {
            var c=await db.Controllers.Where(x=>x.DeviceId==id)
                .Select(x=>new{x.FirmwareVersion,x.LastSeenAt,Issued=x.CredentialHash!=null}).SingleAsync();
            p.Version(c);
            if(c.Issued || c.LastSeenAt!=null) p.Block("Контролер мав ключ або виходив на зв’язок.");
        }
        if(item.Key.Kind=="Luminaire")
        {
            var l=await db.Luminaires.Where(x=>x.DeviceId==id).Select(x=>new{x.RowVersion,x.LastCommandVersion}).SingleAsync();
            p.Version(l);
            if(l.LastCommandVersion!=0) p.Block("Для світильника вже видавали команди.");
        }
        if(item.Key.Kind=="Sensor")
            p.Version(await db.Sensors.Where(x=>x.DeviceId==id).Select(x=>new{x.SensorTypeId,x.MinValue,x.MaxValue,x.SamplingIntervalSeconds}).SingleAsync());
        await Links(p,db.LuminaireAssignments.Where(x=>x.LuminaireId==id || x.ControllerId==id));
        await Operations(p,db.ControlOperations.Where(x=>x.TargetLuminaireId==id));
        await Evidence(p,db.Database.SqlQuery<string>($"""
            SELECT CONCAT(N'Прив’язка датчика №',SensorAssignmentId) AS [Value] FROM dbo.SensorAssignments WHERE SensorId={id} OR LuminaireId={id}
            UNION ALL SELECT CONCAT(N'Повідомлення №',MIN(MessageId)) FROM dbo.DeviceMessages WHERE ControllerId={id} OR SourceDeviceId={id} HAVING COUNT_BIG(*)>0
            UNION ALL SELECT CONCAT(N'Інцидент №',IncidentId) FROM dbo.Incidents WHERE DeviceId={id}
            UNION ALL SELECT CONCAT(N'Робота №',MaintenanceId) FROM dbo.MaintenanceRecords WHERE DeviceId={id}
            UNION ALL SELECT CONCAT(N'Команда №',CommandId) FROM dbo.LightingCommands WHERE LuminaireId={id}
            UNION ALL SELECT CONCAT(N'Контролер як виконавець, аудит №',AuditId) FROM dbo.AuditLogs WHERE ControllerId={id}
            """));
        // Стани, вимірювання та енергія обов’язково мають прив’язку або повідомлення.
        p.Kept.Add("Інші пристрої, довідники та журнал аудиту");
    }

    private static async Task Evidence(RemovalPlan p,IQueryable<string> q)
    {
        foreach(var x in await q.OrderBy(v=>v).Take(30).ToListAsync()) p.Block(x);
    }

    private async Task Employee(RemovalPlan p,Guid id)
    {
        var u=await db.Database.SqlQuery<EmployeeInfo>($"""
            SELECT u.Id,u.UserName,u.IsActive,u.ConcurrencyStamp,u.CreatedAt,
              CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.AspNetUserRoles a JOIN dbo.AspNetRoles r ON r.Id=a.RoleId
               WHERE r.NormalizedName='ADMINISTRATOR' AND a.UserId=u.Id) THEN 1 ELSE 0 END AS bit) AS IsAdmin
            FROM dbo.AspNetUsers u WHERE u.Id={id}
            """).SingleOrDefaultAsync()??throw new KeyNotFoundException();
        p.Items.Add(new("Employee",p.Id,u.UserName??"Працівник"));
        p.Version(u);
        if(u.IsActive) p.Block("Обліковий запис активний.");
        if(u.Id==p.Actor) p.Block("Не можна видалити власний обліковий запис.");
        if(u.IsAdmin && !await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] FROM dbo.AspNetUserRoles a JOIN dbo.AspNetRoles r ON r.Id=a.RoleId
            JOIN dbo.AspNetUsers u ON a.UserId=u.Id WHERE r.NormalizedName='ADMINISTRATOR' AND u.IsActive=1 AND u.Id<>{id}
            """).AnyAsync()) p.Block("Потрібен інший активний адміністратор.");
        var roles=await db.Database.SqlQuery<Guid>($"SELECT RoleId AS [Value] FROM dbo.AspNetUserRoles WHERE UserId={id}").OrderBy(x=>x).ToListAsync();
        p.Version(roles);
        p.Kept.Add($"Спільні ролі та аудит. Буде вилучено зв’язків з ролями — {roles.Count}.");
        await Evidence(p,db.Database.SqlQuery<string>($"""
            SELECT CONCAT(N'Автор або вхід, аудит №',AuditId) AS [Value] FROM dbo.AuditLogs WHERE UserId={id}
                OR (EntityType='Employee' AND EntityId=CONVERT(nvarchar(36),{id}) AND Action IN ('Login','Logout'))
            UNION ALL SELECT CONCAT(N'Завдання №',AssignmentId) FROM dbo.IncidentAssignments WHERE DispatcherUserId={id} OR TechnicianUserId={id} OR CancelledByUserId={id}
            UNION ALL SELECT CONCAT(N'Архівний запис сповіщення №',NotificationId) FROM dbo.NotificationOutbox WHERE RecipientId={id}
            UNION ALL SELECT CONCAT(N'Робота №',MaintenanceId) FROM dbo.MaintenanceRecords WHERE TechnicianUserId={id}
            UNION ALL SELECT CONCAT(N'Підтвердження події №',IncidentId) FROM dbo.Incidents WHERE AcknowledgedByUserId={id}
            UNION ALL SELECT CONCAT(N'Конфігурація №',AssignmentId) FROM dbo.LuminaireAssignments WHERE AssignedByUserId={id}
            UNION ALL SELECT CONCAT(N'Прив’язка датчика №',SensorAssignmentId) FROM dbo.SensorAssignments WHERE AssignedByUserId={id}
            UNION ALL SELECT CONCAT(N'Профіль №',ProfileId) FROM dbo.LightingProfiles WHERE CreatedByUserId={id}
            UNION ALL SELECT CONCAT(N'Версія профілю №',ProfileVersionId) FROM dbo.LightingProfileVersions WHERE CreatedByUserId={id}
            UNION ALL SELECT N'Обліковий запис має дані входу або додаткові права Identity.'
                WHERE EXISTS(SELECT 1 FROM dbo.AspNetUserLogins WHERE UserId={id})
                   OR EXISTS(SELECT 1 FROM dbo.AspNetUserTokens WHERE UserId={id})
                   OR EXISTS(SELECT 1 FROM dbo.AspNetUserClaims WHERE UserId={id})
            """));
        await Operations(p,db.ControlOperations.Where(x=>x.InitiatedByUserId==id));
    }
    private sealed record EmployeeInfo(Guid Id,string? UserName,bool IsActive,string? ConcurrencyStamp,DateTime CreatedAt,bool IsAdmin);

    private async Task History(RemovalPlan p)
    {
        var keys=p.Items.Select(x=>new Target(x.Kind,int.Parse(x.Id))).ToHashSet();
        var device=keys.SingleOrDefault(x=>x.IsDevice);
        var restored=new HashSet<long>();
        var impacted=new HashSet<Target>();
        var logs=await db.AuditLogs.AsNoTracking().Where(a=>a.Result=="Success" &&
            (a.Action=="CascadeRestored" || a.Action=="CascadeDeactivated" || a.Action=="PermanentlyDeleted" ||
             a.Action.EndsWith("Replaced") || a.EntityType=="Device" || a.EntityType=="Controller" ||
             a.EntityType=="Luminaire" || a.EntityType=="Sensor" || a.EntityType=="City" || a.EntityType=="Street" ||
             a.EntityType=="Zone" || a.EntityType=="Group" || a.EntityType=="LightingGroup" ||
             a.EntityType=="LuminaireAssignment" || a.EntityType=="SensorAssignment" ||
             a.EntityType=="ControlOperation" || a.EntityType=="MaintenanceRecord" || a.EntityType=="IncidentAssignment"))
            .OrderByDescending(a=>a.AuditId).ToListAsync();
        foreach(var row in logs)
        {
            if(row.Action=="PermanentlyDeleted") { restored.UnionWith(Affected(row)); continue; }
            if(row.Action is CascadeHistory.Restoration or CascadeHistory.Deactivation)
            {
                var evt=CascadeHistory.Parse(row);
                if(evt==null){p.Block($"Склад операції №{row.AuditId} неможливо перевірити.");continue;}
                if(evt.SourceId is long source) restored.Add(source);
                var members=evt.Changes.Where(c=>keys.Contains(c.After.Key)).ToList();
                if(evt.Lamps.Any(l=>keys.Contains(new("Controller",l.Controller)) || keys.Contains(new("Luminaire",l.Lamp))
                    || keys.Contains(new("Zone",l.Zone)) || l.Group.HasValue && keys.Contains(new("Group",l.Group.Value)))
                   || evt.Sensors.Any(l=>keys.Contains(new("Sensor",l.Sensor)) || keys.Contains(new("Luminaire",l.Lamp))))
                    p.Block($"В аудиті №{row.AuditId} є історія прив’язок.");
                if(members.Count==0) continue;
                if(evt.SourceId==null && !restored.Contains(row.AuditId) && members.Any(m=>!impacted.Contains(m.After.Key)))
                    p.Operations.Add(new(row.AuditId,row.CreatedAt,evt.Root));
                foreach(var m in members) impacted.Add(m.After.Key);
                continue;
            }
            if(row.EntityType is "LuminaireAssignment" or "SensorAssignment" or "MaintenanceRecord" or
               "ControlOperation" or "IncidentAssignment" || row.Action.EndsWith("Replaced",StringComparison.OrdinalIgnoreCase))
            {
                // Історичний номер прив’язки і номер пристрою можуть збігатися. Порівнюємо тільки типізовані поля.
                foreach(var json in new[]{row.PreviousValues,row.NewValues})
                {
                    if(json==null) continue;
                    try
                    {
                        using var snapshot=JsonDocument.Parse(json);
                        if(References(snapshot.RootElement,keys,device))
                            p.Block($"Історія використання в аудиті №{row.AuditId}.");
                    }
                    catch(JsonException){p.Block($"Неможливо перевірити історичний запис №{row.AuditId}.");}
                }
            }
            if(row.Action.EndsWith("Replaced",StringComparison.OrdinalIgnoreCase))
            {
                if(!device.Valid) continue;
                try
                {
                    using var doc=JsonDocument.Parse(row.NewValues??"");
                    if(row.EntityId==p.Id || doc.RootElement.GetProperty("NewDevice").GetProperty("DeviceId").GetInt32()==device.Id
                        || doc.RootElement.GetProperty("OldDevice").GetProperty("DeviceId").GetInt32()==device.Id)
                        p.Block($"Заміна обладнання в аудиті №{row.AuditId}.");
                }
                catch(Exception ex) when(ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
                { p.Block($"Не вдалося перевірити заміну №{row.AuditId}."); }
                continue;
            }
            if(!int.TryParse(row.EntityId,out var id)) continue;
            var target=new Target(row.EntityType switch{"Device"=>device.Kind,"LightingGroup"=>"Group",_=>row.EntityType??""},id);
            if(!keys.Contains(target)) continue;
            p.Version(row.AuditId);
            if(row.Action is "TerritoryDeactivated" or "DeviceDeactivated")
            {
                if(impacted.Add(target)) p.Operations.Add(new(row.AuditId,row.CreatedAt,target));
            }
            else if(row.Action is "DeviceActivated" or "TerritoryActivated") impacted.Add(target);
            else if(row.Action is not ("DeviceCreated" or "DeviceUpdated" or "TerritoryCreated" or "TerritoryUpdated" or "SimulatorRevoked"))
                p.Block($"Ключ або інша історія використання, аудит №{row.AuditId}.");
        }
    }

    private static bool References(JsonElement e,HashSet<Target> keys,Target device,string? field=null)
    {
        if(e.ValueKind==JsonValueKind.Array)
            return e.EnumerateArray().Any(v=>References(v,keys,device,field));
        if(e.ValueKind==JsonValueKind.Object)
            return e.EnumerateObject().Any(p=>References(p.Value,keys,device,p.Name));
        if(e.ValueKind!=JsonValueKind.Number || !e.TryGetInt32(out int id)) return false;
        return field switch {
            "DeviceId" or "SourceDeviceId"=>device.Valid && id==device.Id,
            "LuminaireId" or "TargetLuminaireId" or "Lamps"=>keys.Contains(new("Luminaire",id)),
            "ControllerId"=>keys.Contains(new("Controller",id)),
            "SensorId"=>keys.Contains(new("Sensor",id)),
            "ZoneId"=>keys.Contains(new("Zone",id)),
            "GroupId" or "TargetGroupId"=>keys.Contains(new("Group",id)),
            _=>false
        };
    }

    // Не покладаємося на поведінку ON DELETE незнайомої версії схеми.
    private async Task Schema(RemovalPlan p)
    {
        string[] tables=p.Kind switch {
            "Employee"=>["AspNetUsers","AspNetUserRoles"],
            "Luminaire"=>["Devices","Luminaires"], "Controller"=>["Devices","Controllers"],
            "Sensor"=>["Devices","Sensors"], _=>["Cities","Streets","Zones","LightingGroups"] };
        var refs=await db.Database.SqlQueryRaw<Reference>("""
            SELECT OBJECT_NAME(f.referenced_object_id) AS [Parent],
                CONCAT(OBJECT_NAME(f.parent_object_id),'.',COL_NAME(f.parent_object_id,f.parent_column_id)) AS [Child],
                CAST(CASE WHEN k.is_disabled=1 OR k.is_not_trusted=1 OR OBJECT_SCHEMA_NAME(k.parent_object_id)<>'dbo'
                    OR k.delete_referential_action<>0 AND OBJECT_NAME(k.parent_object_id) NOT IN
                    ('AspNetUserRoles','AspNetUserClaims','AspNetUserLogins','AspNetUserTokens') THEN 1 ELSE 0 END AS bit) AS [Unsafe]
            FROM sys.foreign_key_columns f JOIN sys.foreign_keys k ON f.constraint_object_id=k.object_id
            """).ToListAsync();
        foreach(var r in refs.Where(r=>tables.Contains(r.Parent)))
            if(r.Unsafe || !Known(r.Parent).Contains(r.Child))
                p.Block("Структура залежностей змінилася. Потрібна перевірка схеми.");
        var triggers=await db.Database.SqlQueryRaw<string>("""
            SELECT OBJECT_NAME(parent_id) AS [Value] FROM sys.triggers t
            WHERE t.is_disabled=0 AND OBJECTPROPERTY(t.object_id,'ExecIsDeleteTrigger')=1
            """).ToListAsync();
        if(triggers.Any(tables.Contains)) p.Block("Виявлено додатковий тригер видалення. Потрібна перевірка схеми.");
    }
    private sealed record Reference(string Parent,string Child,bool Unsafe);
    private static string[] Known(string parent)=>parent switch {
        "Cities"=>["Streets.CityId","Zones.CityId"],
        "Streets"=>["Zones.StreetId","Zones.CityId"],
        "Zones"=>["LightingGroups.ZoneId","LuminaireAssignments.ZoneId"],
        "LightingGroups"=>["LuminaireAssignments.GroupId","LuminaireAssignments.ZoneId","ControlOperations.TargetGroupId"],
        "Devices"=>["Controllers.DeviceId","Controllers.DeviceType","Sensors.DeviceId","Sensors.DeviceType",
            "Luminaires.DeviceId","Luminaires.DeviceType","MaintenanceRecords.DeviceId","DeviceMessages.SourceDeviceId","Incidents.DeviceId"],
        "Controllers"=>["DeviceMessages.ControllerId","LuminaireAssignments.ControllerId","AuditLogs.ControllerId"],
        "Sensors"=>["SensorAssignments.SensorId"],
        "Luminaires"=>["SensorAssignments.LuminaireId","ControlOperations.TargetLuminaireId","LuminaireAssignments.LuminaireId"],
        "AspNetUsers"=>["AspNetUserClaims.UserId","AspNetUserLogins.UserId","AspNetUserRoles.UserId","AspNetUserTokens.UserId",
            "AuditLogs.UserId","ControlOperations.InitiatedByUserId","IncidentAssignments.DispatcherUserId",
            "IncidentAssignments.TechnicianUserId","IncidentAssignments.CancelledByUserId","Incidents.AcknowledgedByUserId",
            "LightingProfiles.CreatedByUserId","LightingProfileVersions.CreatedByUserId","LuminaireAssignments.AssignedByUserId",
            "MaintenanceRecords.TechnicianUserId","SensorAssignments.AssignedByUserId","NotificationOutbox.RecipientId"],
        _=>[]
    };

    public async Task<int> Confirm(string kind,string id,string stamp,string reason,bool confirmed,ClaimsPrincipal user)
    {
        if(!Valid(kind,id) || !confirmed || string.IsNullOrWhiteSpace(reason) || reason.Length>1000 || string.IsNullOrEmpty(stamp))
            throw new ArgumentException();
        await using var tx=db.Database.CurrentTransaction==null ?
            await db.Database.BeginTransactionAsync(IsolationLevel.Serializable):null;
        var transaction=db.Database.CurrentTransaction!;
        if(transaction.GetDbTransaction().IsolationLevel!=IsolationLevel.Serializable) throw new CascadeConflictException();
        if(tx==null) await transaction.CreateSavepointAsync("BeforeRemoval");
        try
        {
            await AdminGuard.Check(db,user,true);
            var p=await Preview(kind,id,user);
            if(p.Items.Count==0 || p.Blockers.Count!=0 || p.Stamp!=stamp) throw new CascadeConflictException();
            await DeleteRows(p);
            var snapshot=p.Items.Select(x=>new{x.Kind,x.Id}).ToArray();
            audit.AddForPrincipal(user,"PermanentlyDeleted",kind,id,new { Items=snapshot },
                new { Deleted=snapshot, Counts=snapshot.GroupBy(a=>a.Kind).ToDictionary(g=>g.Key,g=>g.Count()),
                    AffectedOperations=p.Operations.Select(o=>o.Id).ToArray() },reason.Trim());
            await db.SaveChangesAsync();
            if(tx!=null) await tx.CommitAsync();
            return snapshot.Length;
        }
        catch
        {
            if(tx==null) await transaction.RollbackToSavepointAsync("BeforeRemoval");
            throw;
        }
    }

    private static void Expect(int actual,int expected)
    {
        if(actual!=expected) throw new CascadeConflictException();
    }
    private async Task DeleteRows(RemovalPlan p)
    {
        if(p.Kind=="Employee")
        {
            var id=Guid.Parse(p.Id);
            int links=await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM dbo.AspNetUserRoles WHERE UserId={id}").SingleAsync();
            Expect(await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM dbo.AspNetUserRoles WHERE UserId={id}"),links);
            Expect(await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM dbo.AspNetUsers WHERE Id={id} AND IsActive=0"),1);
            return;
        }
        int n=int.Parse(p.Id);
        if(new Target(p.Kind,n).IsDevice)
        {
            Expect(p.Kind switch{
                "Controller"=>await db.Controllers.Where(x=>x.DeviceId==n).ExecuteDeleteAsync(),
                "Sensor"=>await db.Sensors.Where(x=>x.DeviceId==n).ExecuteDeleteAsync(),
                "Luminaire"=>await db.Luminaires.Where(x=>x.DeviceId==n).ExecuteDeleteAsync(),
                _=>throw new CascadeConflictException()
            },1);
            Expect(await db.Devices.Where(x=>x.DeviceId==n && x.DeactivatedAt!=null).ExecuteDeleteAsync(),1);
            return;
        }
        foreach(var k in new[]{"Group","Zone","Street","City"})
        {
            int[] ids=p.Items.Where(i=>i.Kind==k).Select(i=>int.Parse(i.Id)).ToArray();
            if(ids.Length==0) continue;
            Expect(k switch {
                "Group"=>await db.LightingGroups.Where(x=>ids.Contains(x.GroupId) && !x.IsActive).ExecuteDeleteAsync(),
                "Zone"=>await db.Zones.Where(x=>ids.Contains(x.ZoneId) && !x.IsActive).ExecuteDeleteAsync(),
                "Street"=>await db.Streets.Where(x=>ids.Contains(x.StreetId) && !x.IsActive).ExecuteDeleteAsync(),
                "City"=>await db.Cities.Where(x=>ids.Contains(x.CityId) && !x.IsActive).ExecuteDeleteAsync(),
                _=>throw new CascadeConflictException()
            },ids.Length);
        }
    }
}

using SmartLighting.Application;
using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Infrastructure.Data;
using SmartLighting.Infrastructure.History;

namespace SmartLighting.Web.Controllers;

public record ReportRow(string Code, string Group, string Source, string Quality, decimal? Energy,
    decimal? Baseline, int Intervals, int LampId, int? GroupId, string CurrentGroup);
public record HistoryRow(DateTime At,string Code,string Event,string Value);
public sealed class Report
{
    public DateTime Start { get; init; }
    public DateTime End { get; init; }
    public int? Group { get; init; }
    public string? Code { get; init; }
    public Dictionary<int,string> Groups { get; set; } = new();
    public List<ReportRow> Rows { get; } = [];
    public List<HistoryRow> Events { get; } = [];
}

[Authorize(Roles="Dispatcher")]
public sealed class ReportsController(SmartLightingDbContext db) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(DateTime? from,DateTime? to,int? group,string? code,bool csv=false)
    {
        var today = KyivTime.Local(DateTime.UtcNow).Date;
        if (!KyivTime.TryUtc(from ?? today, out var start) || !KyivTime.TryUtc(to ?? today.AddDays(1), out var end))
            return BadRequest(KyivTime.Invalid);
        if (!ModelState.IsValid || (end-start).TotalMinutes < 1 || (KyivTime.Local(end)-KyivTime.Local(start)).TotalDays > 93)
            return BadRequest("Виберіть період від однієї хвилини до 93 днів.");
        var sites = await db.LightingGroups.AsNoTracking().OrderBy(x=>x.Name).ThenBy(x=>x.GroupId)
            .Select(x=>new Site(x.Zone.CityId,x.Zone.City.Name,x.Zone.StreetId,
                x.Zone.Street == null ? null : x.Zone.Street.Name,x.ZoneId,x.Zone.Name,x.GroupId,x.Name))
            .ToDictionaryAsync(x=>x.GroupId!.Value);
        var model = new Report { Start = start, End = end, Group = group, Code = code,
            Groups = sites.ToDictionary(x=>x.Key,x=>$"{x.Value.Group} · №{x.Key} · {x.Value.Zone} · {x.Value.City}") };
        var locations = db.LuminaireAssignments.AsNoTracking().Where(a=>a.ValidFrom < end &&
            (a.ValidTo == null || a.ValidTo > start));
        if (group != null) locations = locations.Where(a=>a.GroupId == group);
        if (!string.IsNullOrWhiteSpace(code)) locations = locations.Where(a=>a.Luminaire.Device.DeviceCode.Contains(code));
        var assignments = locations.Select(a=>a.AssignmentId);
        var energy = await db.EnergyConsumptions.AsNoTracking().Where(e=>assignments.Contains(e.AssignmentId)
            && e.IntervalStart >= start && e.IntervalEnd <= end)
            .GroupBy(e=>new { e.Assignment.Luminaire.Device.DeviceCode, e.Assignment.LuminaireId, e.Assignment.GroupId,
                e.Source, e.DataQuality, e.IsComparable })
            .Select(g=>new {g.Key, N=g.Count(), First=g.Min(e=>e.IntervalStart),Last=g.Max(e=>e.IntervalStart), Sum=g.Sum(e=>e.EnergyKwh), Base=g.Sum(e=>e.BaselineEnergyKwh)})
            .ToListAsync();
        var keys = energy.Select(row => row.Key.GroupId).OfType<int>().Distinct()
            .SelectMany(id => sites[id].Keys());
        var names = await HistoryNames.Load(db,keys);
        foreach(var g in energy.OrderBy(x=>x.Key.DeviceCode).ThenBy(x=>x.Key.GroupId)
            .ThenBy(x=>x.Key.Source).ThenBy(x=>x.Key.DataQuality).ThenBy(x=>x.Key.IsComparable))
        {
            var site = sites.GetValueOrDefault(g.Key.GroupId ?? -1);
            model.Rows.Add(new(g.Key.DeviceCode,site?.Caption(names,g.First,g.Last) ?? "Без групи",
               g.Key.Source switch {"Measured"=>"Виміряно","Calculated"=>"Розраховано",_=>"Невідомо"},
               g.Key.DataQuality switch {"Complete"=>"Повні","Partial"=>"Часткові",_=>"Невідомі"},
               g.Key.Source=="Unknown"?null:g.Sum,g.Key.IsComparable?g.Base:null,g.N,
               g.Key.LuminaireId,g.Key.GroupId,site?.Caption() ?? "Без групи"));
        }
        if (csv)
        {
            static string Cell(string s) => "\"" + ("=+-@".Contains(s.TrimStart().FirstOrDefault())?"'":"")
                + s.Replace("\"","\"\"").Replace("\r"," ").Replace("\n"," ") + "\"";
            static string Num(decimal? x)=>x?.ToString(CultureInfo.InvariantCulture)??"";
            var lines=new StringBuilder("Від UTC;До UTC;Код;Група на початку інтервалів;Джерело;Якість;Інтервали;кВт·год;База;Розрахункове зниження споживання порівняно з роботою на 100 %, кВт·год;ID світильника;ID групи;Поточні назви довідників\r\n");
            foreach(var r in model.Rows)
                lines.AppendLine($"{start:yyyy-MM-dd HH:mm};{end:yyyy-MM-dd HH:mm};{Cell(r.Code)};{Cell(r.Group)};{r.Source};{r.Quality};{r.Intervals};{Num(r.Energy)};{Num(r.Baseline)};{Num(r.Baseline-r.Energy)};{r.LampId};{r.GroupId};{Cell(r.CurrentGroup)}");
            return File(Encoding.UTF8.GetBytes("\uFEFF"+lines),"text/csv; charset=utf-8","SmartLighting.csv");
        }
        var commands = await db.LightingCommands.AsNoTracking().Where(c=>assignments.Contains(c.AssignmentId)
            && c.CreatedAt>=start && c.CreatedAt<end).OrderByDescending(c=>c.CreatedAt).Take(50)
            .Select(c=>new { c.CreatedAt,c.LuminaireAssignment.Luminaire.Device.DeviceCode,c.ExecutionStatus,c.TargetBrightness,c.CommandVersion,c.CommandId,c.AssignmentId,c.ProfileVersionId }).ToListAsync();
        model.Events.AddRange(commands.Select(c=>new HistoryRow(c.CreatedAt,c.DeviceCode, $"Команда №{c.CommandId} · v{c.CommandVersion}",
            $"Ціль {c.TargetBrightness:0.##} % · результат зараз — {AuditText.Title(c.ExecutionStatus)} · конфігурація №{c.AssignmentId} · ID версії профілю {c.ProfileVersionId?.ToString() ?? "—"}")));
        var states=await db.LuminaireStateHistories.AsNoTracking().Where(s=>assignments.Contains(s.AssignmentId)
            && s.DeviceMessage.OccurredAt>=start && s.DeviceMessage.OccurredAt<end)
            .OrderByDescending(s=>s.DeviceMessage.OccurredAt).Take(50)
            .Select(s=>new {s.DeviceMessage.OccurredAt,s.Assignment.Luminaire.Device.DeviceCode,s.ActualBrightness,s.ControlMode,s.DataQuality,s.HealthStatus,s.AssignmentId,s.ProfileVersionId,s.CommandId}).ToListAsync();
        model.Events.AddRange(states.Select(s=>new HistoryRow(s.OccurredAt,s.DeviceCode,"Стан",
            (s.ActualBrightness.HasValue?$"{s.ActualBrightness:0.##} %":"Невідомо")+$" · {AuditText.Title(s.ControlMode)} · {AuditText.Title(s.DataQuality)} · {AuditText.Title(s.HealthStatus)} · конфігурація №{s.AssignmentId} · ID версії профілю {s.ProfileVersionId?.ToString() ?? "—"}" + (s.CommandId.HasValue ? $" · команда №{s.CommandId}" : ""))));
        var samples = await db.Telemetries.AsNoTracking().Where(m=>m.DeviceMessage.OccurredAt>=start &&
            m.DeviceMessage.OccurredAt<end && locations.Any(a=>a.LuminaireId==m.SensorAssignment.LuminaireId &&
            a.ValidFrom<=m.DeviceMessage.OccurredAt && (a.ValidTo==null||a.ValidTo>m.DeviceMessage.OccurredAt)))
            .OrderByDescending(m=>m.DeviceMessage.OccurredAt).Take(50)
            .Select(m=>new {m.DeviceMessage.OccurredAt,m.SensorAssignment.Luminaire.Device.DeviceCode,
                m.SensorAssignment.Sensor.SensorType.Code,m.Value, SensorCode=m.SensorAssignment.Sensor.Device.DeviceCode,m.SensorAssignmentId}).ToListAsync();
        model.Events.AddRange(samples.Select(m=>new HistoryRow(m.OccurredAt,m.DeviceCode,AuditText.Title(m.Code),$"{m.Value?.ToString("0.##") ?? "—"} · {m.SensorCode} · прив’язка датчика №{m.SensorAssignmentId}")));
        var faults=db.Incidents.AsNoTracking().Where(i=>i.OpenedAt>=start && i.OpenedAt<end);
        if(group!=null || !string.IsNullOrWhiteSpace(code))faults=faults.Where(i=>locations.Any(a=>
            (a.LuminaireId==i.DeviceId || db.SensorAssignments.Any(s=>s.SensorId==i.DeviceId && s.LuminaireId==a.LuminaireId &&
                s.ValidFrom<=i.OpenedAt && (s.ValidTo==null || s.ValidTo>i.OpenedAt))) && a.ValidFrom<=i.OpenedAt && (a.ValidTo==null || a.ValidTo>i.OpenedAt)));
        var events = await faults.OrderByDescending(i=>i.OpenedAt).Take(50)
            .Select(i=>new { i.OpenedAt,i.Device.DeviceCode,i.Description,i.ResolvedAt,i.IncidentId }).ToListAsync();
        model.Events.AddRange(events.Select(i=>new HistoryRow(i.OpenedAt,i.DeviceCode,
            "Подія №"+i.IncidentId,i.Description + (i.ResolvedAt is DateTime closed ? $" · закрито {KyivTime.Local(closed):dd.MM.yyyy HH:mm}" : " · досі відкрита"))));
        return View(model);
    }
}

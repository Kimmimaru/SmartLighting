using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Infrastructure.Data;
using SmartLighting.Infrastructure.Identity;
using SmartLighting.Infrastructure.Lighting;
using SmartLighting.Infrastructure.Repairs;

namespace SmartLighting.Web.Controllers;

[Authorize(Roles = "Administrator,Dispatcher,Technician")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class OperationsController(SmartLightingDbContext db, LiveService live,
    LiveCache cache, RepairService repairs) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        ViewData["Test"] = await live.IsTest();
        return View();
    }

    [HttpGet]
    public async Task<IActionResult> Snapshot()
    {
        var now = LiveService.Now;
        var eligible = live.CurrentAssignmentIds(now);
        var dispatch = User.IsInRole("Dispatcher");
        var lamps = await db.VwCurrentLuminaireStates.AsNoTracking()
            .OrderBy(x=>x.DeviceCode)
            .Select(x=>new { State=x, Eligible=dispatch && eligible.Contains(x.AssignmentId ?? -1) })
            .ToListAsync();
        var targets = lamps.Where(l => l.Eligible).ToDictionary(l => l.State.LuminaireId,l => {
            var x = l.State;
            return ManualTarget.At(x.LuminaireId,x.AssignmentId!.Value,x.ManualModeStatus,
                x.LastCommandValidUntil,x.LastCommandId,x.LastIssuedVersion,now);
        });
        var groups = lamps.Where(l => l.Eligible && l.State.GroupId.HasValue)
            .GroupBy(l => l.State.GroupId!.Value)
            .ToDictionary(g => g.Key,g => ManualTarget.Stamp(g.Key,g.Select(l => targets[l.State.LuminaireId])));
        var issues = await db.VwActiveIncidents.AsNoTracking()
            .OrderBy(x=>x.AcknowledgedAt != null).ThenByDescending(x=>x.LastDetectedAt)
            .Select(i=>new { id = i.IncidentId, device = i.DeviceId, code = i.DeviceCode,
                text = i.Description, count = i.OccurrenceCount, severity = i.Severity,
                since = i.OpenedAt, ack = i.AcknowledgedAt }).ToListAsync();
        var demoIds = (await db.LuminaireAssignments.AsNoTracking()
            .Where(a => a.LocationSource=="Simulated" && a.ValidTo==null)
            .Select(a => a.AssignmentId).ToListAsync()).ToHashSet();
        var result = lamps.Select(l=> {
            var x = l.State;
            cache.States.TryGetValue(x.AssignmentId ?? -1,out var s);
            return new { id = x.LuminaireId, code = x.DeviceCode, x.Name, x.AssignmentId, x.ZoneId,
                cancelStamp = l.Eligible ? ManualTarget.Stamp(null,[targets[x.LuminaireId]]) : null,
                groupCancelStamp = x.GroupId is int group && l.Eligible ? groups[group] : null,
                zone = x.ZoneName, street = x.StreetName, city = x.CityName, hint = x.AddressHint,
                x.GroupId, group = x.GroupName, controller = x.ControllerId, x.IsSimulated,
                lat = x.Latitude, lon = x.Longitude, demoLocation = demoIds.Contains(x.AssignmentId ?? -1), link = x.ControllerConnectionStatus,
                actual = x.ActualBrightness, last = x.LastKnownBrightness, at = x.LastStateAt,
                requested = x.LastRequestedBrightness, health = x.LastKnownHealthStatus,
                until = x.LastCommandValidUntil, mode = x.LastKnownMode, status = x.LastCommandStatus, manual = x.ManualModeStatus,
                freshness = x.StateFreshness, lux = x.StateFreshness == "Valid" && s?.Invalid == false ? s.Lux : (decimal?)null,
                ambiguousChannels = x.StateFreshness == "Valid" ? s?.AmbiguousChannels : null,
                motionAt = s?.Memory.LastMotion };
        });
        return Json(new { lamps = result, issues });
    }

    [Authorize(Roles="Dispatcher"), HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Manual([FromForm] int lamp, [FromForm] long assignment, [FromForm] int? group,
        [FromForm] bool cancel, [FromForm] int? level, [FromForm] int? minutes, [FromForm] string reason,
        [FromForm] string? expected = null)
    {
        if (!ModelState.IsValid || (!cancel && (!level.HasValue || !minutes.HasValue)))
            return BadRequest("Перевірте заповнені поля.");
        try
        {
            long id = await live.Manual(lamp, assignment, group, cancel, level ?? 0, minutes ?? 0, reason, User, expected);
            return Json(new { id });
        }
        catch (DeskError ex) { return Conflict(ex.Message); }
        // SQL Server інколи повертає 1205 через стратегію виконання EF Core.
        catch (InvalidOperationException ex) when (ex.GetBaseException() is Microsoft.Data.SqlClient.SqlException { Number: 1205 })
        {
            return Conflict("Інший запит змінив стан. Оновіть карту й повторіть операцію.");
        }
        catch (DbUpdateException) { return Conflict("Стан змінився. Перевірте актуальні дані."); }
        catch (Microsoft.Data.SqlClient.SqlException) { return Conflict("Оновіть стан і повторіть операцію."); }
    }

    [Authorize(Roles="Dispatcher"), HttpGet]
    public async Task<IActionResult> Result(long id)
    {
        var summary = await db.VwOperationResults.AsNoTracking().SingleOrDefaultAsync(o=>o.OperationId == id);
        if (summary == null) return NotFound();
        var rows = await db.LightingCommands.AsNoTracking().Where(c=>c.OperationId == id)
            .Select(c=>new { code = c.LuminaireAssignment.Luminaire.Device.DeviceCode,
                state = c.ExecutionStatus, error = c.ErrorMessage }).ToListAsync();
        return Json(new { status = summary.OperationStatus, count = summary.ConfirmedCommands, rows });
    }

    [Authorize(Roles="Dispatcher"), HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Acknowledge([FromForm] long id)
    {
        try { await repairs.Dispatch(User,id,new("ack")); return Json(new { id }); }
        catch (RepairConflict ex) { return Conflict(ex.Message); }
        catch (UnauthorizedAccessException) { return Forbid(); }
    }

    [HttpGet, Authorize(Roles="Administrator")]
    public async Task<IActionResult> Keys()
    {
        ViewData["Test"] = await live.IsTest();
        var controllers = await db.Controllers.AsNoTracking().Include(c=>c.Device)
            .Where(c=>c.Device.IsActive == true && c.Device.IsSimulated)
            .OrderBy(c=>c.Device.DeviceCode).ToListAsync();
        return View("Keys",controllers);
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles="Administrator")]
    public async Task<IActionResult> Key(int id, string actionKind)
    {
        if (actionKind is not ("revoke" or "issue")) return BadRequest();
        try
        {
            ViewData["Key"] = await live.Provision(id,actionKind=="revoke",User);
            ViewData["Unit"] = id;
        }
        catch (DeskError e) { ViewData["Error"] = e.Message; }
        return await Keys();
    }
}

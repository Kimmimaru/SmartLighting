using SmartLighting.Application;
using SmartLighting.Infrastructure.Repairs;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Infrastructure.Data;
using SmartLighting.Infrastructure.History;
using SmartLighting.Infrastructure.Identity;
using SmartLighting.Infrastructure.Lighting;
using Record = SmartLighting.Domain.Entities.MaintenanceRecord;

namespace SmartLighting.Web.Controllers;

[Authorize(Roles="Technician")]
public sealed class MaintenanceController(SmartLightingDbContext db, DomainAuditService audit, LiveService live) : Controller
{
    private Guid Author => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    [HttpGet]
    public async Task<IActionResult> Index(string? search, int page = 1)
    {
        var q = db.VwMaintenanceHistories.AsNoTracking().Where(x=>x.TechnicianUserId == Author);
        if (!string.IsNullOrWhiteSpace(search))
        {
            search = search.Trim();
            q = q.Where(x=>x.DeviceCode.Contains(search) || x.WorkType.Contains(search) ||
                x.Description.Contains(search) || x.Result.Contains(search));
        }
        page = Math.Clamp(page,1,100000);
        ViewData["Page"] = page;
        ViewData["Search"] = search;
        var items = await q.OrderByDescending(x=>x.PerformedAt).ThenByDescending(x=>x.MaintenanceId)
            .Skip((page-1)*25).Take(26).ToListAsync();
        ViewData["Locations"] = await db.Locations(items.Take(25).Select(r => new EquipmentPoint(r.DeviceId,r.PerformedAt)));
        ViewData["Names"] = await HistoryNames.Load(db,[NameKey.Person(Author)]);
        return View(items);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(long? id, int? device, long? incident)
    {
        if (id == null && incident.HasValue)
            return RedirectToAction("Details","Events",new { id=incident });
        var item = new Record { DeviceId = device ?? 0, PerformedAt = DateTime.UtcNow };
        if (id.HasValue)
        {
            var stored = await db.MaintenanceRecords.AsNoTracking().SingleOrDefaultAsync(m=>m.MaintenanceId == id);
            if (stored == null) return NotFound();
            if (stored.TechnicianUserId != Author) return Forbid();
            item = stored;
        }
        return await Form(item);
    }

    private async Task<IActionResult> Form(Record item)
    {
        var available = db.Devices.Supported().Where(d => d.IsSimulated).Select(d => d.DeviceId);
        ViewData["Devices"] = await db.Devices.AsNoTracking().Where(d => available.Contains(d.DeviceId) ||
                item.MaintenanceId != 0 && db.MaintenanceRecords.Any(r =>
                    r.MaintenanceId == item.MaintenanceId && r.DeviceId == d.DeviceId))
            .OrderBy(d=>d.DeviceCode).ToListAsync();
        return View("Edit",item);
    }

    private static object Snapshot(Record r) => new { r.DeviceId,r.IncidentId,r.PerformedAt,
        r.WorkType,r.Description,r.Result,r.TechnicianUserId };

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit([FromForm] long id,[FromForm] int device,[FromForm] long? incident,
        [FromForm] DateTime performed,[FromForm] string workType,[FromForm] string description,
        [FromForm] string result,[FromForm] string? reason,[FromForm] string? stamp)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        if (!await live.IsTest()) return Conflict("Запис робіт доступний на тестовому стенді.");
        if (!await db.Staff()
            .AnyAsync(x=>x.Id==Author && x.Technician)) return Forbid();
        var now = LiveService.Now;
        var entity = id == 0 ? new Record { CreatedAt = now, TechnicianUserId = Author } :
            await db.MaintenanceRecords.SingleOrDefaultAsync(x=>x.MaintenanceId == id);
        if (entity == null) return NotFound();
        if (entity.TechnicianUserId != Author) return Forbid();
        if (id != 0 && Convert.ToBase64String(entity.RowVersion) != stamp)
            return Conflict("Запис змінено. Поверніться до журналу та відкрийте його повторно.");
        if (incident != entity.IncidentId || (incident.HasValue && device != entity.DeviceId))
            return Conflict("Роботу за подією реєструють з призначеного завдання. Змінити зв’язок не можна.");
        if (!KyivTime.TryUtc(performed, out var utc)) return BadRequest(KyivTime.Invalid);
        if (incident.HasValue && await db.HasTasks() && await db.IncidentAssignments.AnyAsync(a =>
            a.MaintenanceId == id && (a.TechnicianUserId != Author || a.IncidentId != incident || a.AssignedAt > utc)))
            return Conflict("Перевірте зв’язок із завданням та час роботи. Він не може передувати призначенню.");
        var before = id == 0 ? null : Snapshot(entity);
        if ((id == 0 || entity.DeviceId != device) && !await db.Devices.Supported().AnyAsync(d => d.DeviceId == device))
            return BadRequest("Оберіть доступне обладнання.");
        entity.WorkType = workType?.Trim() ?? "";
        entity.Description = description?.Trim() ?? "";
        entity.Result = result?.Trim() ?? "";
        entity.DeviceId = device;
        entity.IncidentId = incident;
        entity.PerformedAt = utc;
        if (!ModelState.IsValid || entity.WorkType.Length is < 1 or > 100 ||
            entity.Description.Length is < 1 or > 2000 || entity.Result.Length is < 1 or > 1000 ||
            entity.PerformedAt == default || entity.PerformedAt > entity.CreatedAt ||
            id != 0 && (string.IsNullOrWhiteSpace(reason) || reason.Length > 500) ||
            !await db.Devices.AnyAsync(d=>d.DeviceId == device && (d.IsSimulated || incident.HasValue) && d.RegisteredAt <= utc) ||
            incident.HasValue && !await db.Incidents.AnyAsync(i=>i.IncidentId == incident &&
                i.DeviceId == device && i.OpenedAt <= utc))
        {
            ViewData["Error"] = "Перевірте поля й час. Робота має відбутися після реєстрації пристрою та відкриття вибраної події і до створення запису.";
            return await Form(entity);
        }
        if (id == 0) db.MaintenanceRecords.Add(entity);
        else entity.UpdatedAt = now;
        try
        {
            await db.ObserveStaff(now,Author);
            await db.SaveChangesAsync();
            audit.AddForPrincipal(User,id == 0 ? "MaintenanceRecorded" : "MaintenanceCorrected",
                "MaintenanceRecord",entity.MaintenanceId.ToString(),before,Snapshot(entity),id == 0 ? null : reason!.Trim());
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateException) { return Conflict("Дані змінилися. Оновіть журнал робіт."); }
        TempData["Saved"]="Роботу збережено. Стан пристрою підтвердить наступна діагностика.";
        return RedirectToAction(nameof(Index));
    }
}

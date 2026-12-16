
using System.Data;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Domain.Entities;
using SmartLighting.Infrastructure.Data;
using SmartLighting.Infrastructure.History;
using SmartLighting.Infrastructure.Identity;
using SmartLighting.Web.Models;

namespace SmartLighting.Web.Controllers;

[Authorize(Roles = "Administrator,Dispatcher,Technician")]
public class SensorAssignmentsController :
    Microsoft.AspNetCore.Mvc.Controller
{
    private readonly SmartLightingDbContext _db;
    private readonly DomainAuditService _audit;

    private readonly ILogger<SensorAssignmentsController>
        _logger;

    public SensorAssignmentsController(
        SmartLightingDbContext db,
        DomainAuditService audit,
        ILogger<SensorAssignmentsController> logger)
    {
        _db = db;
        _audit = audit;
        _logger = logger;
    }

    // 1. Завантаження датчика

    private async Task<Sensor?> LoadSensorAsync(int id)
    {
        return await _db.Sensors.Supported()
            .AsNoTracking()
            .Include(s => s.Device)
            .Include(s => s.SensorType)
            .SingleOrDefaultAsync(s =>
                s.DeviceId == id);
    }

    // 2. Завантаження допустимих світильників

    private IQueryable<LuminaireAssignment> EligibleLamps(
        bool isSimulated,
        DateTime now)
    {
        return _db.LuminaireAssignments
            .AsNoTracking()
            .Where(a =>
                a.ValidFrom <= now &&
                (a.ValidTo == null || a.ValidTo > now) &&

                a.Luminaire.Device.IsActive == true &&
                a.Luminaire.Device.IsSimulated == isSimulated &&

                a.Controller.Device.IsActive == true &&
                a.Controller.Device.IsSimulated == isSimulated &&
                a.Controller.CredentialRevokedAt == null &&

                a.Zone.IsActive &&
                a.Zone.City.IsActive &&

                (a.Zone.StreetId == null ||
                 a.Zone.Street!.IsActive) &&

                (a.GroupId == null ||
                 a.LightingGroup!.IsActive));
    }

    // 3. Знімок історії для аудиту

    private static object Snapshot(SensorAssignment a)
    {
        return new
        {
            a.SensorAssignmentId,
            a.SensorId,
            a.LuminaireId,
            a.ValidFrom,
            a.ValidTo,
            a.AssignedByUserId
        };
    }

    // 4. Захист від конфліктів редагування

    private static string MakeStamp(
        long? assignmentId,
        DateTime? validTo)
    {
        return assignmentId.HasValue
            ? $"{assignmentId.Value}:{validTo?.Ticks ?? 0}"
            : "none";
    }

    // 5. Заповнення даних сторінки

    private async Task FillAsync(
        SensorAssignmentViewModel model,
        Sensor sensor)
    {
        var now = DateTime.UtcNow;

        model.DeviceCode = sensor.Device.DeviceCode;
        model.DeviceName = sensor.Device.Name;
        model.SensorTypeName = sensor.SensorType.Name;

        model.IsActive =
            sensor.Device.IsActive == true;

        model.IsSimulated =
            sensor.Device.IsSimulated;

        model.History = await _db.SensorAssignments
            .AsNoTracking()
            .Where(a =>
                a.SensorId == sensor.DeviceId)
            .OrderByDescending(a => a.ValidFrom)
            .ThenByDescending(a =>
                a.SensorAssignmentId)
            .Select(a => new SensorAssignmentHistoryItem
            {
                SensorAssignmentId =
                    a.SensorAssignmentId,

                LuminaireId = a.LuminaireId,

                LuminaireCode =
                    a.Luminaire.Device.DeviceCode,

                LuminaireName =
                    a.Luminaire.Device.Name,

                ValidFrom = a.ValidFrom,
                ValidTo = a.ValidTo,

                AssignedByUserId =
                    a.AssignedByUserId
            })
            .ToListAsync();

        var keys = model.History.Select(a => new NameKey("Device",a.LuminaireId))
            .Append(new("Device",sensor.DeviceId))
            .Concat(model.History.Select(a => a.AssignedByUserId).OfType<Guid>().Select(NameKey.Person));
        var history = await HistoryNames.Load(_db,keys);
        foreach (var link in model.History)
        {
            string Name(int device) => history.At(new("Device",device),link.ValidFrom) ?? HistoryNames.Unknown;
            link.InitialNames = link.ValidFrom > now ? "Заплановано" :
                $"Датчик — {Name(sensor.DeviceId)} · світильник — {Name(link.LuminaireId)}" +
                (link.AssignedByUserId.HasValue ? $" · призначив(ла) {history.Employee(link.AssignedByUserId,link.ValidFrom)}" : "");
        }

        var current = model.History.FirstOrDefault(a =>
            a.ValidFrom <= now &&
            (a.ValidTo == null || a.ValidTo > now));

        model.CurrentLuminaireId =
            current?.LuminaireId;

        model.CurrentLuminaireCode =
            current?.LuminaireCode;

        model.HasScheduledAssignments =
            model.History.Any(a =>
                a.ValidFrom > now ||
                (a.ValidTo.HasValue &&
                 a.ValidTo.Value > now));

        model.Luminaires = await EligibleLamps(
                sensor.Device.IsSimulated,
                now)
            .OrderBy(a =>
                a.Luminaire.Device.DeviceCode)
            .Select(a => new SelectListItem
            {
                Value = a.LuminaireId.ToString(),

                Text =
                    a.Luminaire.Device.DeviceCode +
                    " — " +
                    a.Luminaire.Device.Name +
                    " / " +
                    a.Zone.Name
            })
            .ToListAsync();
    }

    // 6. Відкриття сторінки
    // id = 0: вибір датчика з картки світильника.
    // id > 0: конкретний датчик та його історія.

    [HttpGet]
    public async Task<IActionResult> Edit(
    int id = 0,
    int? luminaireId = null,
    [FromQuery] int? selectedSensorId = null)
    {
        if (!ModelState.IsValid || id < 0)
            return BadRequest();

        if (selectedSensorId.HasValue)
        {
            if (!User.IsInRole("Administrator"))
                return Forbid();

            if (selectedSensorId.Value <= 0 ||
                !luminaireId.HasValue ||
                luminaireId.Value <= 0)
            {
                return BadRequest();
            }

            return RedirectToAction(
                nameof(Edit),
                new
                {
                    id = selectedSensorId.Value,
                    luminaireId = luminaireId.Value
                });
        }

        if (id == 0)
        {
            if (!User.IsInRole("Administrator"))
                return Forbid();

            if (!luminaireId.HasValue)
                return BadRequest();

            var lamp = await _db.Luminaires
                .AsNoTracking()
                .Include(l => l.Device)
                .SingleOrDefaultAsync(l =>
                    l.DeviceId == luminaireId.Value);

            if (lamp == null)
                return NotFound();

            var now = DateTime.UtcNow;

            var picker = new SensorAssignmentViewModel
            {
                PickerLuminaireId =
                    lamp.DeviceId,

                PickerLuminaireCode =
                    lamp.Device.DeviceCode
            };

            var eligible = await EligibleLamps(
                    lamp.Device.IsSimulated,
                    now)
                .AnyAsync(a =>
                    a.LuminaireId == lamp.DeviceId);

            if (!eligible)
            {
                ModelState.AddModelError(
                    "",
                    "Світильник не має доступної " +
                    "активної конфігурації.");

                return View(picker);
            }

            picker.AvailableSensors =
                await _db.Sensors.Supported()
                    .AsNoTracking()
                    .Where(s =>
                        s.Device.IsActive == true &&

                        s.Device.IsSimulated ==
                            lamp.Device.IsSimulated &&

                        !s.SensorAssignments.Any(a =>
                            a.ValidTo == null ||
                            a.ValidTo > now))
                    .OrderBy(s =>
                        s.Device.DeviceCode)
                    .Select(s => new SelectListItem
                    {
                        Value = s.DeviceId.ToString(),

                        Text =
                            s.Device.DeviceCode +
                            " — " +
                            s.SensorType.Name
                    })
                    .ToListAsync();

            return View(picker);
        }

        var sensor = await LoadSensorAsync(id);

        if (sensor == null)
            return NotFound();

        var model = new SensorAssignmentViewModel
        {
            SensorId = sensor.DeviceId
        };

        await FillAsync(model, sensor);

        var latest = model.History.FirstOrDefault();

        model.Stamp = MakeStamp(
            latest?.SensorAssignmentId,
            latest?.ValidTo);

        model.TargetLuminaireId =
            model.CurrentLuminaireId ??
            luminaireId ??
            0;

        return View(model);
    }

    // 7. Збереження прив'язки

    [HttpPost]
    [Authorize(Roles = "Administrator")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(
        SensorAssignmentViewModel m)
    {
        if (m.SensorId <= 0)
            return BadRequest();

        if (!Guid.TryParse(
                User.FindFirstValue(
                    ClaimTypes.NameIdentifier),
                out var userId))
        {
            return Forbid();
        }

        var sensor = await LoadSensorAsync(m.SensorId);

        if (sensor == null)
            return NotFound();

        m.Reason = m.Reason?.Trim();

        try
        {
            await using var transaction =
                await _db.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable);

            await _db.LockSensorMoveAsync(m.SensorId, m.TargetLuminaireId);

            sensor = await LoadSensorAsync(m.SensorId);

            if (sensor == null)
                return NotFound();

            var now = DateTime.UtcNow;

            now = new DateTime(
                now.Ticks -
                now.Ticks % TimeSpan.TicksPerMillisecond,
                DateTimeKind.Utc);

            // 8. Завантаження останньої прив'язки

            var latest = await _db.SensorAssignments
                .AsNoTracking()
                .Where(a =>
                    a.SensorId == m.SensorId)
                .OrderByDescending(a =>
                    a.ValidFrom)
                .ThenByDescending(a =>
                    a.SensorAssignmentId)
                .FirstOrDefaultAsync();

            var currentStamp = MakeStamp(
                latest?.SensorAssignmentId,
                latest?.ValidTo);

            // 9. Перевірка конфлікту

            if (m.Stamp != currentStamp)
            {
                await transaction.RollbackAsync();

                ViewData["EditConflict"] = true;

                Response.StatusCode =
                    StatusCodes.Status409Conflict;

                await FillAsync(m, sensor);

                return View(m);
            }

            var current = await _db.SensorAssignments
                .SingleOrDefaultAsync(a =>
                    a.SensorId == m.SensorId &&
                    a.ValidTo == null);

            // 10. Перевірка часових інтервалів

            var hasScheduled =
                await _db.SensorAssignments.AnyAsync(a =>
                    a.SensorId == m.SensorId &&
                    (
                        a.ValidFrom > now ||
                        (a.ValidTo.HasValue &&
                         a.ValidTo.Value > now)
                    ));

            if (hasScheduled)
            {
                await transaction.RollbackAsync();
                return await ChannelConflictAsync(m,
                    "Датчик має заплановані або обмежені в часі прив’язки. Перевірте періоди призначення.");
            }

            if (!m.TargetLuminaireId.HasValue ||
                m.TargetLuminaireId.Value < 0)
            {
                ModelState.AddModelError(
                    nameof(m.TargetLuminaireId),
                    "Некоректний вибір світильника.");
            }

            var targetId =
                m.TargetLuminaireId.GetValueOrDefault();

            var oldId =
                current?.LuminaireId ?? 0;

            // 11. Визначення фактичної зміни

            if (!ModelState.IsValid)
            {
                await transaction.RollbackAsync();

                await FillAsync(m, sensor);

                return View(m);
            }

            if (targetId == oldId)
            {
                await transaction.RollbackAsync();

                TempData["Success"] =
                    "Прив'язка датчика не змінилася.";

                return RedirectToAction(
                    nameof(Edit),
                    new { id = m.SensorId });
            }

            if (string.IsNullOrWhiteSpace(m.Reason))
            {
                ModelState.AddModelError(
                    nameof(m.Reason),
                    "Вкажіть причину зміни прив'язки.");
            }

            // 12. Валідація нового світильника

            if (targetId > 0)
            {
                if (sensor.Device.IsActive != true)
                {
                    await transaction.RollbackAsync();
                    return await ChannelConflictAsync(m,
                        "Датчик деактивовано. Оновіть дані й виберіть активний датчик.");
                }

                var validLamp = await EligibleLamps(
                        sensor.Device.IsSimulated,
                        now)
                    .AnyAsync(a =>
                        a.LuminaireId == targetId);

                if (!validLamp)
                {
                    await transaction.RollbackAsync();
                    return await ChannelConflictAsync(m,
                        "Світильник недоступний. Оновіть дані й виберіть активний світильник із сумісною конфігурацією.");
                }
            }

            // 13. Захист історичних вимірювань

            if (current != null)
            {
                if (current.ValidFrom >= now)
                {
                    ModelState.AddModelError(
                        "",
                        "Неможливо завершити " +
                        "поточний часовий інтервал.");
                }

                var hasLaterMeasurements =
                    await _db.Telemetries.AnyAsync(t =>
                        t.SensorAssignmentId ==
                            current.SensorAssignmentId &&

                        t.DeviceMessage.OccurredAt >= now);

                if (hasLaterMeasurements)
                {
                    ModelState.AddModelError(
                        "",
                        "Існують вимірювання за межами " +
                        "запропонованого інтервалу. " +
                        "Перевірте часові позначки.");
                }
            }

            if (!ModelState.IsValid)
            {
                await transaction.RollbackAsync();

                await FillAsync(m, sensor);

                return View(m);
            }

            if (targetId > 0 && await _db.CheckOpeningsAsync(now,
                [(m.SensorId,targetId)], current == null ? [] : [current.SensorAssignmentId]) is { } conflict)
            {
                await transaction.RollbackAsync();
                return await ChannelConflictAsync(m, conflict);
            }

            // 14. Закриття попередньої прив'язки

            object? previous = current == null
                ? null
                : Snapshot(current);

            if (current != null)
            {
                current.ValidTo = now;

                await _db.SaveChangesAsync();
            }

            // 15. Створення нової прив'язки

            SensorAssignment? next = null;

            if (targetId > 0)
            {
                next = new SensorAssignment
                {
                    SensorId = m.SensorId,

                    LuminaireId = targetId,

                    ValidFrom = now,

                    ValidTo = null,

                    AssignedByUserId = userId
                };

                await _db.ObserveScene(now,[],[next]);
                _db.SensorAssignments.Add(next);

                await _db.SaveChangesAsync();
            }

            // 16. Визначення операції аудиту

            var action = current == null
                ? "SensorAssigned"
                : next == null
                    ? "SensorDetached"
                    : "SensorReassigned";

            var affectedAssignment =
                next ?? current!;

            _audit.AddForPrincipal(
                User,
                action,
                "SensorAssignment",

                affectedAssignment
                    .SensorAssignmentId.ToString(),

                previousValues: previous,

                newValues:
                    Snapshot(affectedAssignment),

                reason: m.Reason);

            await _db.SaveChangesAsync();

            // 17. Атомарне завершення операції

            await transaction.CommitAsync();

            TempData["Success"] = action switch
            {
                "SensorAssigned" =>
                    "Датчик успішно підключено.",

                "SensorDetached" =>
                    "Датчик від'єднано. " +
                    "Історію прив'язки збережено.",

                _ =>
                    "Датчик перепідключено. " +
                    "Попередню прив'язку збережено."
            };

            return RedirectToAction(
                nameof(Edit),
                new { id = m.SensorId });
        }
        catch (Exception ex) when (SensorChannels.IsConflict(ex))
        {
            _logger.LogWarning(ex, "Concurrent sensor assignment for {SensorId}", m.SensorId);
            _db.ChangeTracker.Clear();
            return await ChannelConflictAsync(m, "Інша операція змінила прив’язки. Оновіть дані перед повторною спробою.");
        }
    }

    private async Task<IActionResult> ChannelConflictAsync(SensorAssignmentViewModel model, string message)
    {
        var sensor = await LoadSensorAsync(model.SensorId);
        if (sensor == null) return Conflict(message);
        Response.StatusCode = StatusCodes.Status409Conflict;
        ViewData["EditConflict"] = true;
        ViewData["ChannelConflict"] = message;
        await FillAsync(model, sensor);
        return View("Edit",model);
    }
}


using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Domain.Entities;
using SmartLighting.Infrastructure.Data;
using SmartLighting.Infrastructure.History;
using SmartLighting.Infrastructure.Identity;
using SmartLighting.Web.Models;

namespace SmartLighting.Web.Controllers;

[Authorize(Roles = "Administrator")]
public class ReplacementsController :
    Microsoft.AspNetCore.Mvc.Controller
{
    private readonly SmartLightingDbContext _db;
    private readonly DomainAuditService _audit;
    private readonly ILogger<ReplacementsController> _logger;

    public ReplacementsController(
        SmartLightingDbContext db,
        DomainAuditService audit,
        ILogger<ReplacementsController> logger)
    {
        _db = db;
        _audit = audit;
        _logger = logger;
    }

    // 1. Єдина часова межа операції

    private static DateTime UtcNow()
    {
        var now = DateTime.UtcNow;

        return new DateTime(
            now.Ticks -
            now.Ticks % TimeSpan.TicksPerMillisecond,
            DateTimeKind.Utc);
    }

    // 2. Знімки для аудиту

    private static object AssignmentSnapshot(
        LuminaireAssignment a)
    {
        return new
        {
            a.AssignmentId,
            a.LuminaireId,
            a.ControllerId,
            a.ZoneId,
            a.GroupId,
            a.IndividualProfileId,
            a.EffectiveProfileVersionId,
            a.RatedPowerAtAssignmentW,
            a.Latitude,
            a.Longitude,
            a.AddressHint,
            a.LocationSource,
            a.ValidFrom,
            a.ValidTo,
            a.AssignedByUserId
        };
    }

    private static object SensorSnapshot(
        SensorAssignment a)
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

    private static object DeviceSnapshot(Device d)
    {
        return new
        {
            d.DeviceId,
            d.DeviceCode,
            d.Name,
            d.IsSimulated,
            d.RegisteredAt,
            d.DeactivatedAt,
            IsActive = d.DeactivatedAt == null
        };
    }

    // 3. Внутрішній план заміни

    private sealed record ReplacementPlan(
        LuminaireAssignment Assignment,
        List<SensorAssignment> SensorAssignments,
        int? EffectiveProfileVersionId,
        LuminaireReplacementViewModel Model);

    // 4. Формування попереднього плану

    private async Task<ReplacementPlan?> BuildPlanAsync(
        int id,
        DateTime now)
    {
        var assignment = await _db.LuminaireAssignments
            .Include(a => a.Luminaire)
                .ThenInclude(l => l.Device)
            .Include(a => a.Controller)
                .ThenInclude(c => c.Device)
            .Include(a => a.Zone)
                .ThenInclude(z => z.City)
            .Include(a => a.Zone)
                .ThenInclude(z => z.Street)
            .Include(a => a.LightingGroup)
            .SingleOrDefaultAsync(a =>
                a.LuminaireId == id &&
                a.ValidTo == null);

        if (assignment == null)
            return null;

        var oldLamp = assignment.Luminaire;
        var oldDevice = oldLamp.Device;

        var model = new LuminaireReplacementViewModel
        {
            OldLuminaireId = id,

            OldDeviceCode = oldDevice.DeviceCode,

            AssignmentId = assignment.AssignmentId,

            ControllerCode =
                assignment.Controller.Device.DeviceCode,

            ZoneName = assignment.Zone.Name,

            GroupName = assignment.LightingGroup?.Name,

            OldRatedPowerW = oldLamp.RatedPowerW,

            Latitude = assignment.Latitude,
            Longitude = assignment.Longitude
        };

        // 5. Перевірка старого світильника

        if (oldDevice.DeactivatedAt != null)
        {
            model.Blockers.Add(
                "Старий світильник деактивований.");
        }

        if (assignment.ValidFrom >= now ||
            oldDevice.RegisteredAt > now)
        {
            model.Blockers.Add(
                "Некоректна часова межа заміни.");
        }

        if (await _db.LuminaireAssignments.AnyAsync(a =>
            a.LuminaireId == id &&
            a.AssignmentId != assignment.AssignmentId &&
            (a.ValidTo == null || a.ValidTo > now)))
        {
            model.Blockers.Add(
                "Існують інші незавершені " +
                "або заплановані конфігурації.");
        }

        // 6. Перевірка контролера та території

        var controller = assignment.Controller;

        if (controller.Device.IsActive != true ||
            controller.CredentialRevokedAt != null ||
            controller.Device.IsSimulated !=
                oldDevice.IsSimulated)
        {
            model.Blockers.Add(
                "Поточний контролер недоступний " +
                "для нової конфігурації.");
        }

        var zone = assignment.Zone;

        if (!zone.IsActive ||
            !zone.City.IsActive ||
            (zone.StreetId.HasValue &&
             zone.Street?.IsActive != true) ||
            (assignment.GroupId.HasValue &&
             assignment.LightingGroup?.IsActive != true))
        {
            model.Blockers.Add(
                "Територія або група деактивована.");
        }

        if (!oldDevice.IsSimulated &&
            assignment.LocationSource == "Simulated")
        {
            model.Blockers.Add(
                "Некоректне джерело координат " +
                "реального обладнання.");
        }

        // 7. Незавершені команди

        if (await _db.LightingCommands.AnyAsync(c =>
            c.LuminaireId == id &&
            (c.ExecutionStatus == "Pending" ||
             c.ManualModeStatus == "Active")))
        {
            model.Blockers.Add(
                "Існують незавершені команди " +
                "або активний ручний режим.");
        }

        // 8. Захист історичних фактів

        var assignmentId = assignment.AssignmentId;

        var hasLaterFacts =
            await _db.LuminaireStateHistories.AnyAsync(s =>
                s.AssignmentId == assignmentId &&
                s.DeviceMessage.OccurredAt >= now)

            ||

            await _db.EnergyConsumptions.AnyAsync(e =>
                e.AssignmentId == assignmentId &&
                e.IntervalEnd > now)

            ||

            await _db.LightingCommands.AnyAsync(c =>
                c.AssignmentId == assignmentId &&
                c.CreatedAt >= now)

            ||

            await _db.CommandAcknowledgements.AnyAsync(a =>
                a.Command.AssignmentId == assignmentId &&
                (a.DeviceMessage.OccurredAt >= now ||
                 a.ExecutedAt >= now));

        if (hasLaterFacts)
        {
            model.Blockers.Add(
                "Заміна може порушити часові межі " +
                "історичних даних.");
        }

        // 9. Залежні датчики

        var sensors = await _db.SensorAssignments
            .Include(a => a.Sensor)
                .ThenInclude(s => s.Device)
            .Include(a => a.Sensor)
                .ThenInclude(s => s.SensorType)
            .Where(a =>
                a.LuminaireId == id &&
                (a.ValidTo == null || a.ValidTo > now))
            .OrderBy(a => a.SensorAssignmentId)
            .ToListAsync();

        if (sensors.RemoveAll(a => !SensorCatalog.Supports(a.Sensor.SensorType.Code)) > 0)
            model.Blockers.Add("Перед заміною потрібно архівувати прив’язки непідтримуваних датчиків.");

        var sensorAssignmentIds = sensors
            .Select(a => a.SensorAssignmentId)
            .ToList();

        var sensorIds = sensors
            .Select(a => a.SensorId)
            .Distinct()
            .ToList();

        if (sensors.Any(a =>
            a.ValidFrom >= now || a.ValidTo != null))
        {
            model.Blockers.Add(
                "Існують заплановані або обмежені " +
                "в часі прив'язки датчиків.");
        }

        if (sensorIds.Count != sensors.Count)
        {
            model.Blockers.Add(
                "Виявлено неоднозначні прив'язки датчиків.");
        }

        if (sensorIds.Count > 0 &&
            await _db.SensorAssignments.AnyAsync(a =>
                sensorIds.Contains(a.SensorId) &&
                !sensorAssignmentIds.Contains(
                    a.SensorAssignmentId) &&
                (a.ValidTo == null || a.ValidTo > now)))
        {
            model.Blockers.Add(
                "Датчики мають інші незавершені " +
                "або заплановані прив'язки.");
        }

        if (sensorAssignmentIds.Count > 0 &&
            await _db.Telemetries.AnyAsync(t =>
                sensorAssignmentIds.Contains(
                    t.SensorAssignmentId) &&
                t.DeviceMessage.OccurredAt >= now))
        {
            model.Blockers.Add(
                "Існують вимірювання датчиків " +
                "за межами запропонованого інтервалу.");
        }

        foreach (var item in sensors)
        {
            var sensorDevice = item.Sensor.Device;

            model.Sensors.Add(
                new LuminaireReplacementSensor
                {
                    AssignmentId =
                        item.SensorAssignmentId,

                    SensorId = item.SensorId,

                    DeviceCode =
                        sensorDevice.DeviceCode,

                    TypeName =
                        item.Sensor.SensorType.Name,

                    IsActive =
                        sensorDevice.IsActive == true,

                    CanTransfer =
                        sensorDevice.IsActive == true &&
                        sensorDevice.RegisteredAt <= now &&
                        sensorDevice.IsSimulated ==
                            oldDevice.IsSimulated
                });
        }

        // 10. Визначення ефективного профілю

        int? profileId =
            assignment.IndividualProfileId ??
            assignment.LightingGroup?.ProfileId;

        if (!profileId.HasValue)
        {
            profileId = await _db.LightingProfiles
                .AsNoTracking()
                .Where(p => p.IsActive && p.IsDefault)
                .Select(p => (int?)p.ProfileId)
                .SingleOrDefaultAsync();
        }

        var profile = await _db.LightingProfileVersions
            .AsNoTracking()
            .Where(v =>
                v.ProfileId == profileId &&
                v.Profile.IsActive &&
                v.CreatedAt <= now)
            .OrderByDescending(v => v.VersionNumber)
            .Select(v => new
            {
                v.ProfileVersionId,
                v.Profile.Name,
                v.VersionNumber
            })
            .FirstOrDefaultAsync();

        if (profile == null)
        {
            model.Blockers.Add(
                "Не знайдено активного ефективного профілю.");
        }
        else
        {
            model.ProfileName =
                profile.Name +
                $" (версія {profile.VersionNumber})";
        }

        // 11. Доступні нові світильники

        model.Candidates = await _db.Luminaires
            .AsNoTracking()
            .Where(l =>
                l.DeviceId != id &&
                l.Device.IsActive == true &&
                l.Device.RegisteredAt <= now &&
                l.Device.IsSimulated ==
                    oldDevice.IsSimulated &&
                l.RatedPowerW > 0 &&
                !l.LuminaireAssignments.Any() &&
                !l.SensorAssignments.Any())
            .OrderBy(l => l.Device.DeviceCode)
            .ThenBy(l => l.DeviceId)
            .Select(l => new LuminaireReplacementCandidate
            {
                DeviceId = l.DeviceId,
                DeviceCode = l.Device.DeviceCode,
                Name = l.Device.Name,
                RatedPowerW = l.RatedPowerW
            })
            .ToListAsync();

        // 12. Відбиток плану заміни

        var preview = new
        {
            Assignment = AssignmentSnapshot(assignment),

            OldDevice = DeviceSnapshot(oldDevice),

            oldLamp.RatedPowerW,

            model.ControllerCode,
            model.ZoneName,
            model.GroupName,
            model.ProfileName,

            EffectiveProfileVersionId =
                profile?.ProfileVersionId,

            SensorAssignments = sensors
                .Select(SensorSnapshot)
                .ToArray(),

            model.Sensors,
            model.Candidates,
            model.Blockers
        };

        var json = JsonSerializer.Serialize(preview);

        model.Stamp = Convert.ToHexString(
            SHA256.HashData(
                Encoding.UTF8.GetBytes(json)));

        return new ReplacementPlan(
            assignment,
            sensors,
            profile?.ProfileVersionId,
            model);
    }

    // 13. Відкриття сторінки заміни

    [HttpGet]
    public async Task<IActionResult> Luminaire(int id)
    {
        if (!ModelState.IsValid || id <= 0)
            return NotFound();

        var plan = await BuildPlanAsync(id, UtcNow());

        if (plan == null)
        {
            TempData["AssignmentError"] =
                "Світильник не має відкритої конфігурації.";

            return RedirectToAction(
                "Details",
                "Equipment",
                new { id });
        }

        return View(plan.Model);
    }

    // 14. Підтвердження заміни

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Luminaire(
        [FromForm] int oldLuminaireId,
        [FromForm] int? newLuminaireId,
        [FromForm] bool? transferSensors,
        [FromForm] bool confirmed,
        [FromForm] string? reason,
        [FromForm] string? stamp)
    {
        if (oldLuminaireId <= 0)
            return BadRequest();

        if (!Guid.TryParse(
                User.FindFirstValue(
                    ClaimTypes.NameIdentifier),
                out var userId))
        {
            return Forbid();
        }

        reason = reason?.Trim();

        try
        {
            await using var transaction =
                await _db.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable);

            await _db.EnterAsync();
            await _db.LockLampsAsync([oldLuminaireId, newLuminaireId ?? 0]);
            var now = UtcNow();

            // Повторне формування плану в транзакції.

            var plan = await BuildPlanAsync(
                oldLuminaireId,
                now);

            if (plan == null)
            {
                return Conflict("Прив’язка змінилася або вже завершена. Оновіть дані.");
            }

            var model = plan.Model;

            var currentStamp = model.Stamp;

            model.NewLuminaireId = newLuminaireId;
            model.TransferSensors = transferSensors;
            model.Confirmed = confirmed;
            model.Reason = reason;

            // 15. Захист від застарілого плану

            if (stamp != currentStamp)
            {
                model.Stamp = stamp ?? "";

                ViewData["EditConflict"] = true;

                Response.StatusCode =
                    StatusCodes.Status409Conflict;

                return View(model);
            }

            // 16. Серверна валідація

            if (!model.CanReplace)
            {
                ModelState.AddModelError(
                    "",
                    "Заміна наразі неможлива.");
            }

            if (!newLuminaireId.HasValue ||
                !model.Candidates.Any(c =>
                    c.DeviceId == newLuminaireId.Value))
            {
                ModelState.AddModelError(
                    nameof(model.NewLuminaireId),
                    "Оберіть доступний новий світильник.");
            }

            if (!transferSensors.HasValue)
            {
                ModelState.AddModelError(
                    nameof(model.TransferSensors),
                    "Оберіть спосіб опрацювання датчиків.");
            }

            if (transferSensors == true &&
                model.Sensors.Any(s => !s.CanTransfer))
            {
                ModelState.AddModelError(
                    nameof(model.TransferSensors),
                    "Не всі датчики можна перенести. " +
                    "Оберіть від'єднання.");
            }

            if (string.IsNullOrWhiteSpace(reason) ||
                reason.Length > 1000)
            {
                ModelState.AddModelError(
                    nameof(model.Reason),
                    "Вкажіть причину заміни " +
                    "довжиною до 1000 символів.");
            }

            if (!confirmed)
            {
                ModelState.AddModelError(
                    nameof(model.Confirmed),
                    "Підтвердьте операцію заміни.");
            }

            if (!ModelState.IsValid)
                return View(model);

            if (transferSensors == true && await _db.CheckOpeningsAsync(now,
                plan.SensorAssignments.Select(a => (a.SensorId, newLuminaireId!.Value)),
                plan.SensorAssignments.Select(a => a.SensorAssignmentId).ToArray()) is { } conflict)
            {
                ModelState.AddModelError("", conflict);
                Response.StatusCode = StatusCodes.Status409Conflict;
                return View(model);
            }

            // 17. Завантаження нового світильника

            var newLamp = await _db.Luminaires
                .Include(l => l.Device)
                .SingleAsync(l =>
                    l.DeviceId == newLuminaireId!.Value);

            var oldAssignment = plan.Assignment;
            var oldDevice = oldAssignment.Luminaire.Device;

            // Знімок до будь-яких змін.

            var previous = new
            {
                OldDevice =
                    DeviceSnapshot(oldDevice),

                NewDevice =
                    DeviceSnapshot(newLamp.Device),

                Configuration =
                    AssignmentSnapshot(oldAssignment),

                Sensors = plan.SensorAssignments
                    .Select(SensorSnapshot)
                    .ToArray()
            };

            // 18. Закриваємо старі прив'язки датчиків

            foreach (var sensor in plan.SensorAssignments)
            {
                sensor.ValidTo = now;
            }

            await _db.SaveChangesAsync();

            // 19. Закриваємо конфігурацію старого світильника

            oldAssignment.ValidTo = now;

            await _db.SaveChangesAsync();

            // 20. Створюємо конфігурацію нового світильника

            var nextAssignment = new LuminaireAssignment
            {
                LuminaireId = newLamp.DeviceId,

                ControllerId =
                    oldAssignment.ControllerId,

                ZoneId = oldAssignment.ZoneId,

                GroupId = oldAssignment.GroupId,

                IndividualProfileId =
                    oldAssignment.IndividualProfileId,

                EffectiveProfileVersionId =
                    plan.EffectiveProfileVersionId!.Value,

                RatedPowerAtAssignmentW =
                    newLamp.RatedPowerW,

                Latitude = oldAssignment.Latitude,

                Longitude = oldAssignment.Longitude,

                AddressHint = oldAssignment.AddressHint,

                LocationSource =
                    oldAssignment.LocationSource,

                ValidFrom = now,

                ValidTo = null,

                AssignedByUserId = userId
            };

            await _db.ObserveScene(now,[nextAssignment],[]);
            _db.LuminaireAssignments.Add(nextAssignment);

            await _db.SaveChangesAsync();

            // 21. Переносимо датчики за вибором адміністратора

            var newSensorAssignments =
                new List<SensorAssignment>();

            if (transferSensors == true)
            {
                foreach (var oldSensor in
                    plan.SensorAssignments)
                {
                    var nextSensor = new SensorAssignment
                    {
                        SensorId = oldSensor.SensorId,

                        LuminaireId = newLamp.DeviceId,

                        ValidFrom = now,

                        ValidTo = null,

                        AssignedByUserId = userId
                    };

                    _db.SensorAssignments.Add(nextSensor);

                    newSensorAssignments.Add(nextSensor);
                }
                await _db.ObserveScene(now,[],newSensorAssignments);

                await _db.SaveChangesAsync();
            }

            // 22. Деактивуємо старий світильник

            oldDevice.DeactivatedAt = now;

            await _db.SaveChangesAsync();

            // 23. Єдиний структурований запис аудиту

            var after = new
            {
                ReplacedAt = now,

                OldDevice =
                    DeviceSnapshot(oldDevice),

                NewDevice =
                    DeviceSnapshot(newLamp.Device),

                ClosedConfiguration =
                    AssignmentSnapshot(oldAssignment),

                NewConfiguration =
                    AssignmentSnapshot(nextAssignment),

                ClosedSensorAssignments =
                    plan.SensorAssignments
                        .Select(SensorSnapshot)
                        .ToArray(),

                NewSensorAssignments =
                    newSensorAssignments
                        .Select(SensorSnapshot)
                        .ToArray(),

                TransferredSensors =
                    transferSensors == true
            };

            _audit.AddForPrincipal(
                User,
                "LuminaireReplaced",
                "Device",
                oldDevice.DeviceId.ToString(),
                previousValues: previous,
                newValues: after,
                reason: reason);

            await _db.SaveChangesAsync();

            // 24. Атомарне завершення заміни

            await transaction.CommitAsync();

            TempData["AssignmentSuccess"] =
                $"Світильник {oldDevice.DeviceCode} " +
                $"замінено на {newLamp.Device.DeviceCode}. " +
                "Попередню історію збережено.";

            return RedirectToAction(
                "Details",
                "Equipment",
                new { id = newLamp.DeviceId });
        }
        catch (Exception ex) when (SensorChannels.IsConflict(ex))
        {
            _logger.LogWarning(ex, "Concurrent changes during equipment replacement");
            _db.ChangeTracker.Clear();
            return Conflict("Прив’язки змінилися. Оновіть сторінку та перевірте план заміни.");
        }
    }


    // ==========================================
    // ЗАМІНА ДАТЧИКА
    // ==========================================

    private sealed record SensorReplacementPlan(
        SensorAssignment Assignment,
        SensorReplacementViewModel Model);

    // 1. Формування плану заміни датчика

    private async Task<SensorReplacementPlan?>
        BuildSensorPlanAsync(int id, DateTime now)
    {
        var assignment = await _db.SensorAssignments.Supported()
            .Include(a => a.Sensor)
                .ThenInclude(s => s.Device)
            .Include(a => a.Sensor)
                .ThenInclude(s => s.SensorType)
            .Include(a => a.Luminaire)
                .ThenInclude(l => l.Device)
            .SingleOrDefaultAsync(a =>
                a.SensorId == id &&
                a.ValidTo == null);

        if (assignment == null)
            return null;

        var sensor = assignment.Sensor;
        var device = sensor.Device;

        var model = new SensorReplacementViewModel
        {
            OldSensorId = id,

            OldDeviceCode = device.DeviceCode,

            SensorTypeName = sensor.SensorType.Name,

            LuminaireId = assignment.LuminaireId,

            LuminaireCode =
                assignment.Luminaire.Device.DeviceCode,

            AssignmentId =
                assignment.SensorAssignmentId,

            MinValue = sensor.MinValue,

            MaxValue = sensor.MaxValue,

            Unit = sensor.SensorType.Unit,

            SamplingIntervalSeconds =
                sensor.SamplingIntervalSeconds
        };

        // 2. Перевірка старого датчика

        if (device.IsActive != true)
        {
            model.Blockers.Add(
                "Старий датчик деактивовано.");
        }

        if (device.RegisteredAt > now ||
            assignment.ValidFrom >= now)
        {
            model.Blockers.Add(
                "Некоректна часова межа заміни.");
        }

        if (await _db.SensorAssignments.AnyAsync(a =>
            a.SensorId == id &&
            a.SensorAssignmentId !=
                assignment.SensorAssignmentId &&
            (a.ValidTo == null || a.ValidTo > now)))
        {
            model.Blockers.Add(
                "Датчик має інші незавершені " +
                "або заплановані прив'язки.");
        }

        // 3. Перевірка світильника та його конфігурації

        var lampConfiguration =
            await _db.LuminaireAssignments
                .AsNoTracking()
                .Where(a =>
                    a.LuminaireId ==
                        assignment.LuminaireId &&

                    a.ValidFrom <= now &&
                    (a.ValidTo == null ||
                     a.ValidTo > now) &&

                    a.Luminaire.Device.IsActive == true &&

                    a.Luminaire.Device.IsSimulated ==
                        device.IsSimulated &&

                    a.Controller.Device.IsActive == true &&

                    a.Controller.Device.IsSimulated ==
                        device.IsSimulated &&

                    a.Controller.CredentialRevokedAt == null &&

                    a.Zone.IsActive &&
                    a.Zone.City.IsActive &&

                    (a.Zone.StreetId == null ||
                     a.Zone.Street!.IsActive) &&

                    (a.GroupId == null ||
                     a.LightingGroup!.IsActive))
                .Select(a => new
                {
                    a.AssignmentId,
                    a.ControllerId,
                    a.ZoneId,
                    a.GroupId,
                    a.EffectiveProfileVersionId
                })
                .SingleOrDefaultAsync();

        if (lampConfiguration == null)
        {
            model.Blockers.Add(
                "Світильник не має доступної " +
                "чинної конфігурації.");
        }

        // 4. Незавершені команди

        if (await _db.LightingCommands.AnyAsync(c =>
            c.LuminaireId ==
                assignment.LuminaireId &&
            (c.ExecutionStatus == "Pending" ||
             c.ManualModeStatus == "Active")))
        {
            model.Blockers.Add(
                "Світильник має незавершені команди " +
                "або активний ручний режим.");
        }

        // 5. Захист історичних вимірювань

        if (await _db.Telemetries.AnyAsync(t =>
            t.SensorAssignmentId ==
                assignment.SensorAssignmentId &&
            t.DeviceMessage.OccurredAt >= now))
        {
            model.Blockers.Add(
                "Існують вимірювання за межами " +
                "запропонованого часового інтервалу.");
        }

        // 6. Доступні датчики для заміни

        model.Candidates = await _db.Sensors.Supported()
            .AsNoTracking()
            .Where(s =>
                s.DeviceId != id &&

                s.Device.IsActive == true &&

                s.Device.RegisteredAt <= now &&

                s.SensorTypeId ==
                    sensor.SensorTypeId &&

                s.Device.IsSimulated ==
                    device.IsSimulated &&

                s.MaxValue > s.MinValue &&

                s.SamplingIntervalSeconds > 0 &&

                !s.SensorAssignments.Any())
            .OrderBy(s => s.Device.DeviceCode)
            .ThenBy(s => s.DeviceId)
            .Select(s => new SensorReplacementCandidate
            {
                DeviceId = s.DeviceId,

                DeviceCode = s.Device.DeviceCode,

                Name = s.Device.Name,

                MinValue = s.MinValue,

                MaxValue = s.MaxValue,

                SamplingIntervalSeconds =
                    s.SamplingIntervalSeconds
            })
            .ToListAsync();

        // 7. Захист від застарілого плану

        var preview = new
        {
            Device = DeviceSnapshot(device),

            Assignment = SensorSnapshot(assignment),

            sensor.SensorTypeId,

            sensor.MinValue,

            sensor.MaxValue,

            sensor.SamplingIntervalSeconds,

            model.LuminaireCode,

            model.SensorTypeName,

            model.Unit,

            LampConfiguration = lampConfiguration,

            model.Candidates,

            model.Blockers
        };

        model.Stamp = Convert.ToHexString(
            SHA256.HashData(
                Encoding.UTF8.GetBytes(
                    JsonSerializer.Serialize(preview))));

        return new SensorReplacementPlan(
            assignment,
            model);
    }

    // 8. Відкриття сторінки заміни

    [HttpGet]
    public async Task<IActionResult> ReplaceSensor(int id)
    {
        if (!ModelState.IsValid || id <= 0)
            return NotFound();

        var plan = await BuildSensorPlanAsync(
            id,
            UtcNow());

        if (plan == null)
        {
            TempData["SensorReplacementError"] =
                "Датчик не має відкритої прив'язки.";

            return RedirectToAction(
                "Edit",
                "SensorAssignments",
                new { id });
        }

        return View(plan.Model);
    }

    // 9. Підтвердження заміни датчика

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReplaceSensor(
        [FromForm] int oldSensorId,
        [FromForm] int? newSensorId,
        [FromForm] bool confirmed,
        [FromForm] string? reason,
        [FromForm] string? stamp)
    {
        if (oldSensorId <= 0)
            return BadRequest();

        if (!Guid.TryParse(
            User.FindFirstValue(
                ClaimTypes.NameIdentifier),
            out var userId))
        {
            return Forbid();
        }

        reason = reason?.Trim();

        try
        {
            await using var transaction =
                await _db.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable);

            await _db.LockSensorMoveAsync(oldSensorId, null);
            var now = UtcNow();

            var plan = await BuildSensorPlanAsync(
                oldSensorId,
                now);

            if (plan == null)
            {
                return Conflict("Прив’язка змінилася або вже завершена. Оновіть дані.");
            }

            var model = plan.Model;

            model.NewSensorId = newSensorId;
            model.Reason = reason;
            model.Confirmed = confirmed;

            // 10. Перевірка актуальності плану

            if (stamp != model.Stamp)
            {
                model.Stamp = stamp ?? "";

                ViewData["EditConflict"] = true;

                Response.StatusCode =
                    StatusCodes.Status409Conflict;

                return View(model);
            }

            // 11. Серверна валідація

            if (!model.CanReplace)
            {
                ModelState.AddModelError(
                    "",
                    "Заміна датчика наразі неможлива.");
            }

            if (!newSensorId.HasValue ||
                !model.Candidates.Any(c =>
                    c.DeviceId == newSensorId.Value))
            {
                ModelState.AddModelError(
                    nameof(model.NewSensorId),
                    "Оберіть допустимий датчик.");
            }

            if (string.IsNullOrWhiteSpace(reason) ||
                reason.Length > 1000)
            {
                ModelState.AddModelError(
                    nameof(model.Reason),
                    "Вкажіть причину заміни " +
                    "довжиною до 1000 символів.");
            }

            if (!confirmed)
            {
                ModelState.AddModelError(
                    nameof(model.Confirmed),
                    "Підтвердьте операцію заміни.");
            }

            if (!ModelState.IsValid)
                return View(model);

            if (await _db.CheckOpeningsAsync(now, [(newSensorId!.Value,plan.Assignment.LuminaireId)],
                plan.Assignment.SensorAssignmentId) is { } conflict)
            {
                ModelState.AddModelError("", conflict);
                Response.StatusCode = StatusCodes.Status409Conflict;
                return View(model);
            }

            // 12. Завантаження нового датчика

            var newSensor = await _db.Sensors.Supported()
                .Include(s => s.Device)
                .SingleAsync(s =>
                    s.DeviceId == newSensorId!.Value);

            var oldAssignment = plan.Assignment;

            var oldSensor = oldAssignment.Sensor;

            var oldDevice = oldSensor.Device;

            // 13. Знімок попереднього стану

            var previous = new
            {
                OldDevice =
                    DeviceSnapshot(oldDevice),

                NewDevice =
                    DeviceSnapshot(newSensor.Device),

                Assignment =
                    SensorSnapshot(oldAssignment),

                OldParameters = new
                {
                    oldSensor.SensorTypeId,
                    oldSensor.MinValue,
                    oldSensor.MaxValue,
                    oldSensor.SamplingIntervalSeconds
                }
            };

            // 14. Закриття старої прив'язки

            oldAssignment.ValidTo = now;

            await _db.SaveChangesAsync();

            // 15. Підключення нового датчика

            var nextAssignment = new SensorAssignment
            {
                SensorId = newSensor.DeviceId,

                LuminaireId =
                    oldAssignment.LuminaireId,

                ValidFrom = now,

                ValidTo = null,

                AssignedByUserId = userId
            };

            await _db.ObserveScene(now,[],[nextAssignment]);
            _db.SensorAssignments.Add(nextAssignment);

            await _db.SaveChangesAsync();

            // 16. Деактивація старого датчика

            oldDevice.DeactivatedAt = now;

            await _db.SaveChangesAsync();

            // 17. Аудит

            var after = new
            {
                ReplacedAt = now,

                OldDevice =
                    DeviceSnapshot(oldDevice),

                NewDevice =
                    DeviceSnapshot(newSensor.Device),

                ClosedAssignment =
                    SensorSnapshot(oldAssignment),

                NewAssignment =
                    SensorSnapshot(nextAssignment),

                NewParameters = new
                {
                    newSensor.SensorTypeId,
                    newSensor.MinValue,
                    newSensor.MaxValue,
                    newSensor.SamplingIntervalSeconds
                }
            };

            _audit.AddForPrincipal(
                User,
                "SensorReplaced",
                "Device",
                oldDevice.DeviceId.ToString(),
                previousValues: previous,
                newValues: after,
                reason: reason);

            await _db.SaveChangesAsync();

            // 18. Завершення транзакції

            await transaction.CommitAsync();

            TempData["Success"] =
                $"Датчик {oldDevice.DeviceCode} " +
                $"замінено на {newSensor.Device.DeviceCode}. " +
                "Попередню історію збережено.";

            return RedirectToAction(
                "Edit",
                "SensorAssignments",
                new { id = newSensor.DeviceId });
        }
        catch (Exception ex) when (SensorChannels.IsConflict(ex))
        {
            _logger.LogWarning(ex, "Concurrent changes during equipment replacement");
            _db.ChangeTracker.Clear();
            return Conflict("Прив’язки змінилися. Оновіть сторінку та перевірте план заміни.");
        }
    }


    // ==========================================
    // ЗАМІНА КОНТРОЛЕРА
    // ==========================================

    private sealed record ControllerReplacementPlan(
        SmartLighting.Domain.Entities.Controller OldController,
        List<LuminaireAssignment> Assignments,
        ControllerReplacementViewModel Model);

    // 1. Формування плану заміни

    private async Task<ControllerReplacementPlan?>
        BuildControllerPlanAsync(int id, DateTime now)
    {
        var controller = await _db.Controllers
            .Include(c => c.Device)
            .SingleOrDefaultAsync(c => c.DeviceId == id);

        if (controller == null)
            return null;

        var model = new ControllerReplacementViewModel
        {
            OldControllerId = id,
            OldDeviceCode = controller.Device.DeviceCode,
            FirmwareVersion = controller.FirmwareVersion
        };

        if (controller.Device.IsActive != true)
        {
            model.Blockers.Add(
                "Контролер деактивовано.");
        }

        if (controller.Device.RegisteredAt > now)
        {
            model.Blockers.Add(
                "Некоректна дата реєстрації контролера.");
        }

        // 2. Завантаження всіх незавершених конфігурацій

        var assignments = await _db.LuminaireAssignments
            .Include(a => a.Luminaire)
                .ThenInclude(l => l.Device)
            .Include(a => a.Zone)
                .ThenInclude(z => z.City)
            .Include(a => a.Zone)
                .ThenInclude(z => z.Street)
            .Include(a => a.LightingGroup)
            .Where(a =>
                a.ControllerId == id &&
                (a.ValidTo == null || a.ValidTo > now))
            .OrderBy(a => a.AssignmentId)
            .ToListAsync();

        if (assignments.Count == 0)
        {
            model.Blockers.Add(
                "Контролер не має світильників для перенесення.");
        }

        if (assignments.Any(a =>
            a.ValidFrom >= now || a.ValidTo != null))
        {
            model.Blockers.Add(
                "Існують заплановані або обмежені " +
                "в часі конфігурації.");
        }

        var lampIds = assignments
            .Select(a => a.LuminaireId)
            .Distinct()
            .ToList();

        var assignmentIds = assignments
            .Select(a => a.AssignmentId)
            .ToList();

        // 3. Захист від неоднозначних конфігурацій

        if (lampIds.Count != assignments.Count ||
            await _db.LuminaireAssignments.AnyAsync(a =>
                lampIds.Contains(a.LuminaireId) &&
                !assignmentIds.Contains(a.AssignmentId) &&
                (a.ValidTo == null || a.ValidTo > now)))
        {
            model.Blockers.Add(
                "Світильники мають інші незавершені " +
                "або заплановані конфігурації.");
        }

        // 4. Незавершені команди

        if (await _db.LightingCommands.AnyAsync(c =>
            (
                lampIds.Contains(c.LuminaireId) ||
                c.LuminaireAssignment.ControllerId == id
            ) &&
            (
                c.ExecutionStatus == "Pending" ||
                c.ManualModeStatus == "Active"
            )))
        {
            model.Blockers.Add(
                "Існують незавершені команди " +
                "або активний ручний режим.");
        }

        // 5. Захист історичних фактів

        var hasLaterFacts =
            await _db.LuminaireStateHistories.AnyAsync(s =>
                assignmentIds.Contains(s.AssignmentId) &&
                s.DeviceMessage.OccurredAt >= now)

            ||

            await _db.EnergyConsumptions.AnyAsync(e =>
                assignmentIds.Contains(e.AssignmentId) &&
                e.IntervalEnd > now)

            ||

            await _db.LightingCommands.AnyAsync(c =>
                assignmentIds.Contains(c.AssignmentId) &&
                c.CreatedAt >= now)

            ||

            await _db.CommandAcknowledgements.AnyAsync(a =>
                assignmentIds.Contains(a.Command.AssignmentId) &&
                (
                    a.DeviceMessage.OccurredAt >= now ||
                    a.ExecutedAt >= now
                ))

            ||

            await _db.Telemetries.AnyAsync(t =>
                lampIds.Contains(
                    t.SensorAssignment.LuminaireId) &&
                t.DeviceMessage.ControllerId == id &&
                t.DeviceMessage.OccurredAt >= now);

        if (hasLaterFacts)
        {
            model.Blockers.Add(
                "Заміна може порушити часові межі " +
                "історичних даних.");
        }

        // 6. Завантаження прив'язок датчиків

        var sensorLinks = await _db.SensorAssignments.Supported()
            .AsNoTracking()
            .Where(a =>
                lampIds.Contains(a.LuminaireId) &&
                (a.ValidTo == null || a.ValidTo > now))
            .OrderBy(a => a.SensorAssignmentId)
            .Select(a => new
            {
                a.SensorAssignmentId,
                a.SensorId,
                a.LuminaireId,
                a.ValidFrom,
                a.ValidTo
            })
            .ToListAsync();

        // 7. Визначення профілю за замовчуванням

        var defaultProfileId = await _db.LightingProfiles
            .AsNoTracking()
            .Where(p => p.IsActive && p.IsDefault)
            .Select(p => (int?)p.ProfileId)
            .SingleOrDefaultAsync();

        // 8. Перевірка кожного світильника

        foreach (var a in assignments)
        {
            var lamp = a.Luminaire;
            var code = lamp.Device.DeviceCode;

            if (lamp.Device.IsActive != true ||
                lamp.Device.IsSimulated !=
                    controller.Device.IsSimulated ||
                lamp.Device.RegisteredAt > now ||
                lamp.RatedPowerW <= 0)
            {
                model.Blockers.Add(
                    $"{code}: некоректний стан обладнання.");
            }

            if (!a.Zone.IsActive ||
                !a.Zone.City.IsActive ||
                (a.Zone.StreetId.HasValue &&
                 a.Zone.Street?.IsActive != true) ||
                (a.GroupId.HasValue &&
                 a.LightingGroup?.IsActive != true))
            {
                model.Blockers.Add(
                    $"{code}: територія або група деактивована.");
            }

            if (!lamp.Device.IsSimulated &&
                a.LocationSource == "Simulated")
            {
                model.Blockers.Add(
                    $"{code}: некоректне джерело координат.");
            }

            // Ефективний профіль визначаємо заново.

            var profileId =
                a.IndividualProfileId ??
                a.LightingGroup?.ProfileId ??
                defaultProfileId;

            var versionId =
                await _db.LightingProfileVersions
                    .AsNoTracking()
                    .Where(v =>
                        v.ProfileId == profileId &&
                        v.Profile.IsActive &&
                        v.CreatedAt <= now)
                    .OrderByDescending(v => v.VersionNumber)
                    .Select(v => (int?)v.ProfileVersionId)
                    .FirstOrDefaultAsync();

            if (!versionId.HasValue)
            {
                model.Blockers.Add(
                    $"{code}: немає активної версії профілю.");
            }

            model.Luminaires.Add(
                new ControllerReplacementLamp
                {
                    LuminaireId = a.LuminaireId,
                    AssignmentId = a.AssignmentId,
                    DeviceCode = code,
                    ZoneName = a.Zone.Name,
                    GroupName = a.LightingGroup?.Name,
                    RatedPowerW = lamp.RatedPowerW,
                    EffectiveProfileVersionId = versionId,

                    SensorCount = sensorLinks.Count(s =>
                        s.LuminaireId == a.LuminaireId &&
                        s.ValidFrom <= now &&
                        (s.ValidTo == null || s.ValidTo > now))
                });
        }

        // 9. Доступні контролери для заміни

        model.Candidates = await _db.Controllers
            .AsNoTracking()
            .Where(c =>
                c.DeviceId != id &&
                c.Device.IsActive == true &&
                c.Device.RegisteredAt <= now &&
                c.Device.IsSimulated ==
                    controller.Device.IsSimulated &&
                c.CredentialRevokedAt == null &&
                !c.LuminaireAssignments.Any())
            .OrderBy(c => c.Device.DeviceCode)
            .ThenBy(c => c.DeviceId)
            .Select(c => new ControllerReplacementCandidate
            {
                DeviceId = c.DeviceId,
                DeviceCode = c.Device.DeviceCode,
                Name = c.Device.Name,
                FirmwareVersion = c.FirmwareVersion
            })
            .ToListAsync();

        // 10. Відбиток плану для захисту від конфліктів

        var preview = new
        {
            Device = DeviceSnapshot(controller.Device),

            controller.FirmwareVersion,
            controller.CredentialRevokedAt,

            Assignments = assignments
                .Select(AssignmentSnapshot)
                .ToArray(),

            SensorLinks = sensorLinks,

            model.Luminaires,
            model.Candidates,
            model.Blockers
        };

        model.Stamp = Convert.ToHexString(
            SHA256.HashData(
                Encoding.UTF8.GetBytes(
                    JsonSerializer.Serialize(preview))));

        return new ControllerReplacementPlan(
            controller,
            assignments,
            model);
    }

    // 11. Відкриття сторінки заміни

    [HttpGet]
    public async Task<IActionResult> ReplaceController(int id)
    {
        if (!ModelState.IsValid || id <= 0)
            return NotFound();

        var plan = await BuildControllerPlanAsync(
            id,
            UtcNow());

        if (plan == null)
            return NotFound();

        return View(plan.Model);
    }

    // 12. Підтвердження заміни

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReplaceController(
        [FromForm] int oldControllerId,
        [FromForm] int? newControllerId,
        [FromForm] bool confirmed,
        [FromForm] string? reason,
        [FromForm] string? stamp)
    {
        if (oldControllerId <= 0)
            return BadRequest();

        if (!Guid.TryParse(
                User.FindFirstValue(
                    ClaimTypes.NameIdentifier),
                out var userId))
        {
            return Forbid();
        }

        reason = reason?.Trim();

        try
        {
            await using var transaction =
                await _db.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable);

            var now = UtcNow();

            // Повторна перевірка всередині транзакції

            var plan = await BuildControllerPlanAsync(
                oldControllerId,
                now);

            if (plan == null)
                return NotFound();

            var model = plan.Model;

            model.NewControllerId = newControllerId;
            model.Confirmed = confirmed;
            model.Reason = reason;

            // 13. Захист від конфліктів

            if (stamp != model.Stamp)
            {
                model.Stamp = stamp ?? "";

                ViewData["EditConflict"] = true;

                Response.StatusCode =
                    StatusCodes.Status409Conflict;

                return View(model);
            }

            // 14. Серверна валідація

            if (!model.CanReplace)
            {
                ModelState.AddModelError(
                    "",
                    "Заміна контролера наразі неможлива.");
            }

            if (!newControllerId.HasValue ||
                !model.Candidates.Any(c =>
                    c.DeviceId == newControllerId.Value))
            {
                ModelState.AddModelError(
                    nameof(model.NewControllerId),
                    "Оберіть доступний контролер.");
            }

            if (string.IsNullOrWhiteSpace(reason) ||
                reason.Length > 1000)
            {
                ModelState.AddModelError(
                    nameof(model.Reason),
                    "Вкажіть причину заміни " +
                    "довжиною до 1000 символів.");
            }

            if (!confirmed)
            {
                ModelState.AddModelError(
                    nameof(model.Confirmed),
                    "Підтвердьте операцію заміни.");
            }

            if (!ModelState.IsValid)
                return View(model);

            // 15. Завантаження нового контролера

            var nextController = await _db.Controllers
                .Include(c => c.Device)
                .SingleAsync(c =>
                    c.DeviceId == newControllerId!.Value);

            var oldController = plan.OldController;

            // Знімок попереднього стану без секретів

            var previous = new
            {
                OldDevice =
                    DeviceSnapshot(oldController.Device),

                NewDevice =
                    DeviceSnapshot(nextController.Device),

                oldController.CredentialRevokedAt,

                Assignments = plan.Assignments
                    .Select(AssignmentSnapshot)
                    .ToArray()
            };

            // 16. Закриття старих конфігурацій

            foreach (var a in plan.Assignments)
            {
                a.ValidTo = now;
            }

            await _db.SaveChangesAsync();

            // 17. Створення нових конфігурацій

            var rows = model.Luminaires.ToDictionary(
                l => l.AssignmentId);

            var nextAssignments =
                new List<LuminaireAssignment>();

            foreach (var old in plan.Assignments)
            {
                var row = rows[old.AssignmentId];

                var next = new LuminaireAssignment
                {
                    LuminaireId = old.LuminaireId,

                    ControllerId = nextController.DeviceId,

                    ZoneId = old.ZoneId,
                    GroupId = old.GroupId,

                    IndividualProfileId =
                        old.IndividualProfileId,

                    EffectiveProfileVersionId =
                        row.EffectiveProfileVersionId!.Value,

                    RatedPowerAtAssignmentW =
                        row.RatedPowerW,

                    Latitude = old.Latitude,
                    Longitude = old.Longitude,

                    AddressHint = old.AddressHint,

                    LocationSource = old.LocationSource,

                    ValidFrom = now,
                    ValidTo = null,

                    AssignedByUserId = userId
                };

                _db.LuminaireAssignments.Add(next);

                nextAssignments.Add(next);
            }
            await _db.ObserveScene(now,nextAssignments,[]);

            await _db.SaveChangesAsync();

            // 18. Деактивація старого контролера

            oldController.Device.DeactivatedAt = now;

            // Не переносимо і не розкриваємо секрет.
            // Відкликаємо доступ старого контролера.

            oldController.CredentialRevokedAt ??= now;

            await _db.SaveChangesAsync();

            // 19. Аудит заміни

            var after = new
            {
                ReplacedAt = now,

                OldDevice =
                    DeviceSnapshot(oldController.Device),

                NewDevice =
                    DeviceSnapshot(nextController.Device),

                oldController.CredentialRevokedAt,

                ClosedAssignments = plan.Assignments
                    .Select(AssignmentSnapshot)
                    .ToArray(),

                NewAssignments = nextAssignments
                    .Select(AssignmentSnapshot)
                    .ToArray(),

                TransferredLuminaireCount =
                    nextAssignments.Count,

                SensorAssignmentsChanged = false
            };

            _audit.AddForPrincipal(
                User,
                "ControllerReplaced",
                "Device",
                oldController.DeviceId.ToString(),
                previousValues: previous,
                newValues: after,
                reason: reason);

            await _db.SaveChangesAsync();

            // 20. Завершення транзакції

            await transaction.CommitAsync();

            TempData["ControllerReplacementSuccess"] =
                $"Контролер {oldController.Device.DeviceCode} " +
                $"замінено на {nextController.Device.DeviceCode}. " +
                $"Перенесено світильників: {nextAssignments.Count}.";

            return RedirectToAction(
                "Devices",
                "Equipment",
                new { controllerId = nextController.DeviceId });
        }
        catch (Exception ex) when (
            ex is DbUpdateException ||
            ex is Microsoft.Data.SqlClient.SqlException)
        {
            _logger.LogError(
                ex,
                "Controller replacement failed: {ControllerId}",
                oldControllerId);

            _db.ChangeTracker.Clear();

            TempData["ControllerReplacementError"] =
                "Не вдалося замінити контролер. " +
                "Перевірте залежності та повторіть спробу.";

            return RedirectToAction(
                nameof(ReplaceController),
                new { id = oldControllerId });
        }
    }

}

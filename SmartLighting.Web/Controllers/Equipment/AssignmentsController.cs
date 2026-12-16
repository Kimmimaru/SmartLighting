
using System.Data;
using System.Globalization;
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

[Authorize(Roles = "Administrator")]
public class AssignmentsController :
    Microsoft.AspNetCore.Mvc.Controller
{
    private readonly SmartLightingDbContext _db;
    private readonly DomainAuditService _audit;
    private readonly ILogger<AssignmentsController> _logger;

    public AssignmentsController(
        SmartLightingDbContext db,
        DomainAuditService audit,
        ILogger<AssignmentsController> logger)
    {
        _db = db;
        _audit = audit;
        _logger = logger;
    }

    // 1. Завантаження доступних довідників

    private async Task FillOptionsAsync(
        LuminaireAssignmentFormViewModel model)
    {
        model.Controllers = await _db.Controllers
            .AsNoTracking()
            .Where(c =>
                c.Device.IsActive == true &&
                c.CredentialRevokedAt == null)
            .OrderBy(c => c.Device.DeviceCode)
            .Select(c => new SelectListItem
            {
                Value = c.DeviceId.ToString(),
                Text = c.Device.DeviceCode + " — " +
                    c.Device.Name
            })
            .ToListAsync();

        model.Zones = await _db.Zones
            .AsNoTracking()
            .Where(z =>
                z.IsActive &&
                z.City.IsActive &&
                (z.StreetId == null || z.Street!.IsActive))
            .OrderBy(z => z.City.Name)
            .ThenBy(z => z.Name)
            .Select(z => new SelectListItem
            {
                Value = z.ZoneId.ToString(),
                Text = z.City.Name + " — " + z.Name
            })
            .ToListAsync();

        model.Groups = await _db.LightingGroups
            .AsNoTracking()
            .Where(g =>
                g.IsActive &&
                g.Zone.IsActive &&
                g.Zone.City.IsActive &&
                (g.Zone.StreetId == null ||
                 g.Zone.Street!.IsActive))
            .OrderBy(g => g.Zone.Name)
            .ThenBy(g => g.Name)
            .Select(g => new SelectListItem
            {
                Value = g.GroupId.ToString(),
                Text = g.Zone.Name + " — " + g.Name
            })
            .ToListAsync();

        model.Profiles = await _db.LightingProfiles
           .AsNoTracking()
           .Where(p => p.IsActive)
           .OrderBy(p => p.Name)
           .Select(p => new SelectListItem
        {
           Value = p.ProfileId.ToString(),
           Text = p.Name +
               (p.IsDefault ? " (типовий)" : "")
        })
           .ToListAsync();
    }

    // 2. Відкриття форми первинної конфігурації

    [HttpGet]
    public async Task<IActionResult> Create(int id)
    {
        if (!ModelState.IsValid || id <= 0)
            return NotFound();

        var lamp = await _db.Luminaires
            .AsNoTracking()
            .Include(l => l.Device)
            .SingleOrDefaultAsync(l =>
                l.DeviceId == id);

        if (lamp == null)
            return NotFound();

        var now = DateTime.UtcNow;

        var latest = await _db.LuminaireAssignments
            .AsNoTracking()
            .Where(a => a.LuminaireId == id)
            .OrderByDescending(a => a.ValidFrom)
            .ThenByDescending(a => a.AssignmentId)
            .FirstOrDefaultAsync();

        var model = new LuminaireAssignmentFormViewModel
        {
            LuminaireId = id,

            DeviceCode = lamp.Device.DeviceCode,

            DeviceName = lamp.Device.Name,

            RatedPowerW = lamp.RatedPowerW,

            HasHistory = latest != null,

            ExpectedClosedAssignmentId =
                latest?.AssignmentId,

            LocationSource = lamp.Device.IsSimulated
                ? "Simulated"
                : "Manual"
        };

        // Підставляємо параметри останньої конфігурації

        if (latest != null)
        {
            model.ControllerId = latest.ControllerId;
            model.ZoneId = latest.ZoneId;
            model.GroupId = latest.GroupId;

            model.IndividualProfileId =
                latest.IndividualProfileId;

            model.Latitude = latest.Latitude.ToString(
                "0.000000",
                CultureInfo.InvariantCulture);

            model.Longitude = latest.Longitude.ToString(
                "0.000000",
                CultureInfo.InvariantCulture);

            model.AddressHint = latest.AddressHint;

            model.LocationSource = latest.LocationSource;
        }

        if (lamp.Device.IsActive != true)
        {
            ModelState.AddModelError(
                "",
                "Спочатку необхідно активувати світильник.");

            ViewData["StartBlocked"] = true;
        }

        var hasUnfinishedAssignments =
            await _db.LuminaireAssignments.AnyAsync(a =>
                a.LuminaireId == id &&
                (
                    a.ValidTo == null ||
                    a.ValidTo > now
                ));

        if (hasUnfinishedAssignments)
        {
            ModelState.AddModelError(
                "",
                "Світильник уже має незавершену " +
                "або заплановану конфігурацію.");

            ViewData["StartBlocked"] = true;
        }

        await FillOptionsAsync(model);

        return View(model);
    }


    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        if (!ModelState.IsValid || id <= 0)
            return NotFound();

        var lamp = await _db.Luminaires
            .AsNoTracking()
            .Include(l => l.Device)
            .SingleOrDefaultAsync(l => l.DeviceId == id);

        if (lamp == null)
            return NotFound();

        var now = DateTime.UtcNow;

        var current = await _db.LuminaireAssignments
            .AsNoTracking()
            .SingleOrDefaultAsync(a =>
                a.LuminaireId == id &&
                a.ValidFrom <= now &&
                a.ValidTo == null);

        if (current == null || lamp.Device.IsActive != true)
        {
            return RedirectToAction(
                "Details",
                "Equipment",
                new { id });
        }

        var model = new LuminaireAssignmentFormViewModel
        {
            LuminaireId = id,
            DeviceCode = lamp.Device.DeviceCode,
            DeviceName = lamp.Device.Name,
            RatedPowerW = lamp.RatedPowerW,

            HasHistory = true,
            ExpectedAssignmentId = current.AssignmentId,

            ControllerId = current.ControllerId,
            ZoneId = current.ZoneId,
            GroupId = current.GroupId,

            IndividualProfileId =
                current.IndividualProfileId,

            NewRatedPowerW = lamp.RatedPowerW.ToString(
                "0.###",
                CultureInfo.InvariantCulture),

            Latitude = current.Latitude.ToString(
                "0.000000",
                CultureInfo.InvariantCulture),

            Longitude = current.Longitude.ToString(
                "0.000000",
                CultureInfo.InvariantCulture),

            AddressHint = current.AddressHint,
            LocationSource = current.LocationSource
        };

        await FillOptionsAsync(model);

        return View("Create", model);
    }


    // 3. Перевірка координат

    private decimal? ParseCoordinate(
        string? text,
        decimal limit,
        string field)
    {
        var normalized =
            text?.Trim().Replace(',', '.');

        if (!decimal.TryParse(
                normalized,
                NumberStyles.AllowLeadingSign |
                NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out var value) ||
            value < -limit ||
            value > limit ||
            decimal.Round(value, 6) != value)
        {
            ModelState.AddModelError(
                field,
                $"Допустимий діапазон: від {-limit} до {limit}. " +
                "Не більше шести десяткових знаків.");

            return null;
        }

        return value;
    }

    // 4. Знімок конфігурації для аудиту

    private static object Snapshot(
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

    // 5. Збереження первинної конфігурації


    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(
        LuminaireAssignmentFormViewModel m)
    {
        if (m.LuminaireId <= 0)
            return BadRequest();

        if (!Guid.TryParse(
                User.FindFirstValue(ClaimTypes.NameIdentifier),
                out var userId))
        {
            return Forbid();
        }

        try
        {
            await using var transaction =
                await _db.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable);

            // 1. Завантаження паспортних даних

            var lamp = await _db.Luminaires
                .Include(l => l.Device)
                .SingleOrDefaultAsync(l =>
                    l.DeviceId == m.LuminaireId);

            if (lamp == null)
                return NotFound();

            m.DeviceCode = lamp.Device.DeviceCode;
            m.DeviceName = lamp.Device.Name;
            m.RatedPowerW = lamp.RatedPowerW;
            m.Reason = m.Reason?.Trim();

            var now = DateTime.UtcNow;

            // SQL використовує datetime2(3).
            // Узгоджуємо точність до мілісекунд.

            now = new DateTime(
                now.Ticks -
                now.Ticks % TimeSpan.TicksPerMillisecond,
                DateTimeKind.Utc);

            // 2. Завантаження поточної конфігурації

            var current = await _db.LuminaireAssignments
                .SingleOrDefaultAsync(a =>
                    a.LuminaireId == m.LuminaireId &&
                    a.ValidTo == null);

            var latest = await _db.LuminaireAssignments
                .AsNoTracking()
                .Where(a => a.LuminaireId == m.LuminaireId)
                .OrderByDescending(a => a.ValidFrom)
                .ThenByDescending(a => a.AssignmentId)
                .FirstOrDefaultAsync();

            m.HasHistory = latest != null;

            // 3. Захист від конфлікту редагування

            if (m.IsEdit &&
                (current == null ||
                 current.AssignmentId != m.ExpectedAssignmentId))
            {
                await transaction.RollbackAsync();

                ViewData["EditConflict"] = true;

                Response.StatusCode =
                    StatusCodes.Status409Conflict;

                await FillOptionsAsync(m);

                return View(m);
            }

            if (!m.IsEdit)
            {
                var hasUnfinishedAssignments =
                    await _db.LuminaireAssignments.AnyAsync(a =>
                        a.LuminaireId == m.LuminaireId &&
                        (
                            a.ValidTo == null ||
                            a.ValidTo > now
                        ));

                if (hasUnfinishedAssignments ||
                    latest?.AssignmentId !=
                        m.ExpectedClosedAssignmentId)
                {
                    await transaction.RollbackAsync();

                    ViewData["EditConflict"] = true;

                    Response.StatusCode =
                        StatusCodes.Status409Conflict;

                    await FillOptionsAsync(m);

                    return View(m);
                }

                if (m.HasHistory &&
                    string.IsNullOrWhiteSpace(m.Reason))
                {
                    ModelState.AddModelError(
                        nameof(m.Reason),
                        "Вкажіть причину повторного налаштування.");
                }
            }

            if (lamp.Device.IsActive != true)
            {
                ModelState.AddModelError(
                    "",
                    "Світильник деактивований.");
            }

            // 4. Перевірка можливості зміни конфігурації

            if (m.IsEdit)
            {
                if (current != null &&
                    await HasLaterFactsAsync(
                        current.AssignmentId,
                        now))
                {
                    ModelState.AddModelError(
                        "",
                        "Зміна конфігурації може порушити " +
                        "часові межі історичних даних.");
                }

                if (string.IsNullOrWhiteSpace(m.Reason))
                {
                    ModelState.AddModelError(
                        nameof(m.Reason),
                        "Вкажіть причину зміни конфігурації.");
                }

                if (current != null &&
                    current.ValidFrom >= now)
                {
                    ModelState.AddModelError(
                        "",
                        "Неможливо завершити поточний " +
                        "інтервал конфігурації.");
                }

                var hasFutureAssignments =
                    await _db.LuminaireAssignments.AnyAsync(a =>
                        a.LuminaireId == m.LuminaireId &&
                        a.ValidFrom > now);

                if (hasFutureAssignments)
                {
                    ModelState.AddModelError(
                        "",
                        "Існують майбутні конфігурації, " +
                        "які можуть перекриватися з новою.");
                }

                var hasActiveCommands =
                    await _db.LightingCommands.AnyAsync(c =>
                        c.LuminaireId == m.LuminaireId &&
                        (
                            c.ExecutionStatus == "Pending" ||
                            c.ManualModeStatus == "Active"
                        ));

                if (hasActiveCommands)
                {
                    ModelState.AddModelError(
                        "",
                        "Світильник має незавершені команди " +
                        "або активний ручний режим. " +
                        "Спочатку завершіть ці операції.");
                }
            }

            // 5. Перевірка контролера

            var validController = m.ControllerId.HasValue &&
                await _db.Controllers.AnyAsync(c =>
                    c.DeviceId == m.ControllerId.Value &&
                    c.Device.IsActive == true &&
                    c.CredentialRevokedAt == null &&
                    c.Device.IsSimulated ==
                        lamp.Device.IsSimulated);

            if (!validController)
            {
                ModelState.AddModelError(
                    nameof(m.ControllerId),
                    "Оберіть активний контролер " +
                    "відповідного типу обладнання.");
            }

            // 6. Перевірка ділянки

            var validZone = m.ZoneId.HasValue &&
                await _db.Zones.AnyAsync(z =>
                    z.ZoneId == m.ZoneId.Value &&
                    z.IsActive &&
                    z.City.IsActive &&
                    (
                        z.StreetId == null ||
                        z.Street!.IsActive
                    ));

            if (!validZone)
            {
                ModelState.AddModelError(
                    nameof(m.ZoneId),
                    "Оберіть активну ділянку.");
            }

            // 7. Перевірка групи

            LightingGroup? group = null;

            if (m.GroupId.HasValue)
            {
                group = await _db.LightingGroups
                    .AsNoTracking()
                    .SingleOrDefaultAsync(g =>
                        g.GroupId == m.GroupId.Value &&
                        g.ZoneId == m.ZoneId &&
                        g.IsActive);

                if (group == null)
                {
                    ModelState.AddModelError(
                        nameof(m.GroupId),
                        "Група повинна бути активною " +
                        "та належати вибраній ділянці.");
                }
            }

            // 8. Перевірка координат

            var latitude = ParseCoordinate(
                m.Latitude,
                90,
                nameof(m.Latitude));

            var longitude = ParseCoordinate(
                m.Longitude,
                180,
                nameof(m.Longitude));

            if (m.LocationSource is not
                ("Simulated" or "Manual" or "OpenData"))
            {
                ModelState.AddModelError(
                    nameof(m.LocationSource),
                    "Некоректне джерело координат.");
            }

            if (!lamp.Device.IsSimulated &&
                m.LocationSource == "Simulated")
            {
                ModelState.AddModelError(
                    nameof(m.LocationSource),
                    "Реальне обладнання не може мати " +
                    "змодельоване джерело координат.");
            }

            // 9. Перевірка номінальної потужності

            decimal ratedPower = lamp.RatedPowerW;

            if (m.IsEdit)
            {
                var normalized =
                    m.NewRatedPowerW?.Trim()
                        .Replace(',', '.');

                if (!decimal.TryParse(
                        normalized,
                        NumberStyles.AllowLeadingSign |
                        NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture,
                        out ratedPower) ||
                    ratedPower <= 0 ||
                    ratedPower > 9999999.999m ||
                    decimal.Round(ratedPower, 3) != ratedPower)
                {
                    ModelState.AddModelError(
                        nameof(m.NewRatedPowerW),
                        "Вкажіть додатну потужність. " +
                        "Не більше трьох десяткових знаків.");
                }
            }

            // 10. Перевірка індивідуального профілю

            if (m.IndividualProfileId.HasValue &&
                !await _db.LightingProfiles.AnyAsync(p =>
                    p.ProfileId == m.IndividualProfileId.Value &&
                    p.IsActive))
            {
                ModelState.AddModelError(
                    nameof(m.IndividualProfileId),
                    "Вибраний профіль не існує " +
                    "або деактивований.");
            }

            if (!ModelState.IsValid)
            {
                await transaction.RollbackAsync();

                await FillOptionsAsync(m);

                return View(m);
            }

            // 11. Визначення ефективного профілю

            int? profileId =
                m.IndividualProfileId ?? group?.ProfileId;

            if (!profileId.HasValue)
            {
                profileId = await _db.LightingProfiles
                    .AsNoTracking()
                    .Where(p => p.IsDefault && p.IsActive)
                    .Select(p => (int?)p.ProfileId)
                    .SingleOrDefaultAsync();
            }

            var effectiveVersionId =
                await _db.LightingProfileVersions
                    .AsNoTracking()
                    .Where(v =>
                        v.ProfileId == profileId &&
                        v.Profile.IsActive &&
                        v.CreatedAt <= now)
                    .OrderByDescending(v => v.VersionNumber)
                    .Select(v => (int?)v.ProfileVersionId)
                    .FirstOrDefaultAsync();

            if (!effectiveVersionId.HasValue)
            {
                ModelState.AddModelError(
                    "",
                    "Не знайдено активної версії " +
                    "ефективного профілю освітлення.");

                await transaction.RollbackAsync();

                await FillOptionsAsync(m);

                return View(m);
            }

            var addressHint =
                string.IsNullOrWhiteSpace(m.AddressHint)
                    ? null
                    : m.AddressHint.Trim();

            // 12. Захист від створення однакових версій

            if (current != null &&
                current.ControllerId == m.ControllerId &&
                current.ZoneId == m.ZoneId &&
                current.GroupId == m.GroupId &&
                current.IndividualProfileId ==
                    m.IndividualProfileId &&
                current.EffectiveProfileVersionId ==
                    effectiveVersionId.Value &&
                current.RatedPowerAtAssignmentW == ratedPower &&
                lamp.RatedPowerW == ratedPower &&
                current.Latitude == latitude!.Value &&
                current.Longitude == longitude!.Value &&
                (current.AddressHint ?? "") ==
                    (addressHint ?? "") &&
                current.LocationSource == m.LocationSource)
            {
                await transaction.RollbackAsync();

                TempData["AssignmentSuccess"] =
                    "Параметри конфігурації не змінилися.";

                return RedirectToAction(
                    "Details",
                    "Equipment",
                    new { id = m.LuminaireId });
            }

            // 13. Збереження попередньої конфігурації

            object? previous = current != null
                ? Snapshot(current)
                : latest != null
                    ? Snapshot(latest)
                    : null;

            if (current != null)
            {
                current.ValidTo = now;

                // Спочатку закриваємо старий інтервал.
                await _db.SaveChangesAsync();
            }

            // 14. Оновлення паспортної потужності

            if (lamp.RatedPowerW != ratedPower)
            {
                lamp.RatedPowerW = ratedPower;

                await _db.SaveChangesAsync();
            }

            // 15. Створення нової конфігурації

            var assignment = new LuminaireAssignment
            {
                LuminaireId = m.LuminaireId,
                ControllerId = m.ControllerId!.Value,
                ZoneId = m.ZoneId!.Value,
                GroupId = m.GroupId,

                IndividualProfileId =
                    m.IndividualProfileId,

                EffectiveProfileVersionId =
                    effectiveVersionId.Value,

                RatedPowerAtAssignmentW = ratedPower,

                Latitude = latitude!.Value,
                Longitude = longitude!.Value,
                AddressHint = addressHint,
                LocationSource = m.LocationSource,

                ValidFrom = now,
                ValidTo = null,
                AssignedByUserId = userId
            };

            await _db.ObserveScene(now,[assignment],[]);
            _db.LuminaireAssignments.Add(assignment);

            await _db.SaveChangesAsync();

            // 16. Журналювання

            _audit.AddForPrincipal(
                User,

                current != null
                    ? "LuminaireConfigurationChanged"
                    : m.HasHistory
                        ? "LuminaireConfigurationReopened"
                        : "LuminaireAssigned",

                "LuminaireAssignment",
                assignment.AssignmentId.ToString(),

                previousValues: previous,
                newValues: Snapshot(assignment),
                reason: m.Reason);

            await _db.SaveChangesAsync();

            // 17. Завершення транзакції

            await transaction.CommitAsync();

            TempData["AssignmentSuccess"] =
                current != null
                    ? "Конфігурацію оновлено. " +
                      "Попередню версію збережено в історії."
                    : m.HasHistory
                        ? "Створено нову конфігурацію світильника. " +
                          "Попередню історію збережено."
                        : "Конфігурацію успішно створено.";

            return RedirectToAction(
                "Details",
                "Equipment",
                new { id = m.LuminaireId });
        }
        catch (Exception ex) when (
            ex is DbUpdateException ||
            ex is Microsoft.Data.SqlClient.SqlException)
        {
            _logger.LogError(
                ex,
                "Luminaire configuration operation failed.");

            _db.ChangeTracker.Clear();

            ModelState.AddModelError(
                "",
                "Не вдалося зберегти конфігурацію. " +
                "Перевірте дані та повторіть спробу.");

            await FillOptionsAsync(m);

            return View(m);
        }
    }


    // Завантаження відкритої конфігурації

    private async Task<LuminaireAssignment?>
        LoadOpenAssignmentAsync(int luminaireId)
    {
        return await _db.LuminaireAssignments
            .Include(a => a.Luminaire)
                .ThenInclude(l => l.Device)
            .Include(a => a.Controller)
                .ThenInclude(c => c.Device)
            .Include(a => a.Zone)
            .SingleOrDefaultAsync(a =>
                a.LuminaireId == luminaireId &&
                a.ValidTo == null);
    }

    // Захист історичних фактів

    private async Task<bool> HasLaterFactsAsync(
        long assignmentId,
        DateTime boundary)
    {
        return
            await _db.LuminaireStateHistories.AnyAsync(s =>
                s.AssignmentId == assignmentId &&
                s.DeviceMessage.OccurredAt >= boundary)

            ||

            await _db.EnergyConsumptions.AnyAsync(e =>
                e.AssignmentId == assignmentId &&
                e.IntervalEnd > boundary)

            ||

            await _db.LightingCommands.AnyAsync(c =>
                c.AssignmentId == assignmentId &&
                c.CreatedAt >= boundary);
    }

    // Формування переліку залежностей

    private async Task<CloseLuminaireAssignmentViewModel>
        BuildCloseModelAsync(
            LuminaireAssignment assignment,
            DateTime now)
    {
        var model = new CloseLuminaireAssignmentViewModel
        {
            LuminaireId = assignment.LuminaireId,

            AssignmentId = assignment.AssignmentId,

            ExpectedAssignmentId =
                assignment.AssignmentId,

            DeviceCode =
                assignment.Luminaire.Device.DeviceCode,

            DeviceName =
                assignment.Luminaire.Device.Name,

            ControllerCode =
                assignment.Controller.Device.DeviceCode,

            ZoneName = assignment.Zone.Name,

            ValidFrom = assignment.ValidFrom
        };

        // 1. Часові інтервали

        if (assignment.ValidFrom >= now)
        {
            model.Blockers.Add(
                "Неможливо завершити конфігурацію, " +
                "початок якої ще не настав " +
                "або збігається з моментом завершення.");
        }

        var hasOtherAssignments =
            await _db.LuminaireAssignments.AnyAsync(a =>
                a.LuminaireId == assignment.LuminaireId &&
                a.AssignmentId != assignment.AssignmentId &&
                (
                    a.ValidTo == null ||
                    a.ValidTo > now
                ));

        if (hasOtherAssignments)
        {
            model.Blockers.Add(
                "Світильник має інші незавершені " +
                "або заплановані конфігурації.");
        }

        // 2. Залежні датчики

        var links = _db.SensorAssignments.AsNoTracking().Where(a =>
            a.LuminaireId == assignment.LuminaireId && (a.ValidTo == null || a.ValidTo > now));
        model.ConnectedSensors =
            await links.Supported()
                .OrderBy(a =>
                    a.Sensor.Device.DeviceCode)
                .Select(a =>
                    a.Sensor.Device.DeviceCode)
                .Distinct()
                .ToListAsync();

        if (await links.Select(a => a.SensorId).Distinct().CountAsync() != model.ConnectedSensors.Count)
            model.Blockers.Add("Перед закриттям архівуйте прив’язки непідтримуваних датчиків.");

        if (model.ConnectedSensors.Count > 0)
        {
            model.Blockers.Add(
                $"Необхідно завершити прив'язки датчиків: " +
                $"{model.ConnectedSensors.Count}.");
        }

        // 3. Незавершені команди та ручний режим

        var hasActiveCommands =
            await _db.LightingCommands.AnyAsync(c =>
                c.LuminaireId ==
                    assignment.LuminaireId &&
                (
                    c.ExecutionStatus == "Pending" ||
                    c.ManualModeStatus == "Active"
                ));

        if (hasActiveCommands)
        {
            model.Blockers.Add(
                "Світильник має незавершені команди " +
                "або активний ручний режим.");
        }

        // 4. Захист історичних даних

        if (await HasLaterFactsAsync(
                assignment.AssignmentId,
                now))
        {
            model.Blockers.Add(
                "Існують історичні дані за межами " +
                "запропонованого часового інтервалу.");
        }

        return model;
    }

    // Відкриття сторінки підтвердження

    [HttpGet]
    public async Task<IActionResult> Close(int id)
    {
        if (!ModelState.IsValid || id <= 0)
            return NotFound();

        var assignment =
            await LoadOpenAssignmentAsync(id);

        if (assignment == null)
        {
            TempData["AssignmentError"] =
                "Світильник не має відкритої конфігурації.";

            return RedirectToAction(
                "Details",
                "Equipment",
                new { id });
        }

        var model = await BuildCloseModelAsync(
            assignment,
            DateTime.UtcNow);

        return View(model);
    }

    // Підтвердження завершення конфігурації

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Close(
        [FromForm] int luminaireId,
        [FromForm] long expectedAssignmentId,
        [FromForm] string? reason)
    {
        if (!ModelState.IsValid ||
            luminaireId <= 0 ||
            expectedAssignmentId <= 0)
        {
            return BadRequest();
        }

        if (!Guid.TryParse(
                User.FindFirstValue(
                    ClaimTypes.NameIdentifier),
                out _))
        {
            return Forbid();
        }

        reason = reason?.Trim();

        try
        {
            await using var transaction =
                await _db.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable);

            var assignment =
                await LoadOpenAssignmentAsync(
                    luminaireId);

            if (assignment == null)
            {
                TempData["AssignmentError"] =
                    "Конфігурація вже завершена " +
                    "або більше не доступна.";

                return RedirectToAction(
                    "Details",
                    "Equipment",
                    new { id = luminaireId });
            }

            var now = DateTime.UtcNow;

            now = new DateTime(
                now.Ticks -
                now.Ticks % TimeSpan.TicksPerMillisecond,
                DateTimeKind.Utc);

            var model = await BuildCloseModelAsync(
                assignment,
                now);

            model.Reason = reason;

            // Перевірка конфлікту редагування

            if (assignment.AssignmentId !=
                expectedAssignmentId)
            {
                model.ExpectedAssignmentId =
                    expectedAssignmentId;

                ViewData["EditConflict"] = true;

                Response.StatusCode =
                    StatusCodes.Status409Conflict;

                return View(model);
            }

            // Повторна серверна перевірка залежностей

            if (string.IsNullOrWhiteSpace(reason))
            {
                ModelState.AddModelError(
                    nameof(model.Reason),
                    "Вкажіть причину завершення конфігурації.");
            }

            if (reason?.Length > 1000)
            {
                ModelState.AddModelError(
                    nameof(model.Reason),
                    "Причина не повинна перевищувати " +
                    "1000 символів.");
            }

            if (!model.CanClose)
            {
                ModelState.AddModelError(
                    "",
                    "Спочатку усуньте зазначені залежності.");
            }

            if (!ModelState.IsValid)
                return View(model);

            // Збереження попереднього стану

            var previous = Snapshot(assignment);

            // Завершуємо інтервал, не видаляючи запис

            assignment.ValidTo = now;

            await _db.SaveChangesAsync();

            // Журналювання операції

            _audit.AddForPrincipal(
                User,
                "LuminaireConfigurationClosed",
                "LuminaireAssignment",
                assignment.AssignmentId.ToString(),
                previousValues: previous,
                newValues: Snapshot(assignment),
                reason: reason);

            await _db.SaveChangesAsync();

            await transaction.CommitAsync();

            TempData["AssignmentSuccess"] =
                "Конфігурацію завершено. " +
                "Історію збережено. " +
                "Світильник залишається зареєстрованим.";

            return RedirectToAction(
                "Details",
                "Equipment",
                new { id = luminaireId });
        }
        catch (Exception ex) when (
            ex is DbUpdateException ||
            ex is Microsoft.Data.SqlClient.SqlException)
        {
            _logger.LogError(
                ex,
                "Luminaire configuration closing failed.");

            _db.ChangeTracker.Clear();

            TempData["AssignmentError"] =
                "Не вдалося завершити конфігурацію. " +
                "Перевірте залежності та повторіть спробу.";

            return RedirectToAction(
                nameof(Close),
                new { id = luminaireId });
        }
    }


}

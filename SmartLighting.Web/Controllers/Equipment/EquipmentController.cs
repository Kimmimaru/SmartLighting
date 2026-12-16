
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Infrastructure.Data;
using SmartLighting.Infrastructure.History;
using SmartLighting.Web.Models;

namespace SmartLighting.Web.Controllers;

[Authorize(Roles = "Administrator,Dispatcher,Technician")]
public class EquipmentController : Controller
{
    private readonly SmartLightingDbContext _db;

    public EquipmentController(SmartLightingDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    public async Task<IActionResult> Index(
        [FromQuery] string? search,
        [FromQuery] int? cityId,
        [FromQuery] int? streetId,
        [FromQuery] int? zoneId,
        [FromQuery] int? groupId,
        [FromQuery] string? connectionStatus,
        [FromQuery] string? stateFreshness,
        [FromQuery] int? controllerId)
    {
        var model = new EquipmentIndexViewModel
        {
            Search = search?.Trim(),
            CityId = cityId,
            StreetId = streetId,
            ZoneId = zoneId,
            GroupId = groupId,
            ConnectionStatus = connectionStatus,
            StateFreshness = stateFreshness,
            ControllerId = controllerId
        };

        // Завантаження територіальних довідників

        model.Cities = await _db.Cities
            .AsNoTracking()
            .OrderBy(c => c.Name)
            .Select(c => new SelectListItem
            {
                Value = c.CityId.ToString(),
                Text = c.Name + " — " + c.Region
            })
            .ToListAsync();

        model.Streets = await _db.Streets
            .AsNoTracking()
            .OrderBy(s => s.Name)
            .Select(s => new SelectListItem
            {
                Value = s.StreetId.ToString(),
                Text = s.City.Name + " — " + s.Name
            })
            .ToListAsync();

        model.Zones = await _db.Zones
            .AsNoTracking()
            .OrderBy(z => z.Name)
            .Select(z => new SelectListItem
            {
                Value = z.ZoneId.ToString(),
                Text = z.City.Name + " — " + z.Name
            })
            .ToListAsync();

        model.Groups = await _db.LightingGroups
            .AsNoTracking()
            .OrderBy(g => g.Zone.Name)
            .ThenBy(g => g.Name)
            .Select(g => new SelectListItem
            {
                Value = g.GroupId.ToString(),
                Text = g.Zone.Name + " — " + g.Name
            })
            .ToListAsync();

        model.Controllers = await _db.Controllers
            .AsNoTracking()
            .OrderBy(c => c.Device.DeviceCode)
            .Select(c => new SelectListItem
            {
                Value = c.DeviceId.ToString(),
                Text = c.Device.DeviceCode + " — " + c.Device.Name
            })
            .ToListAsync();

        // Перевірка параметрів фільтрації

        void ValidateId(
            int? value,
            List<SelectListItem> options,
            string field,
            bool allowNone = false)
        {
            if (!value.HasValue)
                return;

            if (allowNone && value.Value == 0)
                return;

            if (!options.Any(o =>
                o.Value == value.Value.ToString()))
            {
                ModelState.AddModelError(
                    field,
                    "Вибраний елемент довідника не існує.");
            }
        }

        ValidateId(cityId, model.Cities, nameof(model.CityId));

        ValidateId(
            streetId, model.Streets,
            nameof(model.StreetId), allowNone: true);

        ValidateId(zoneId, model.Zones, nameof(model.ZoneId));

        ValidateId(
            groupId, model.Groups,
            nameof(model.GroupId), allowNone: true);

        ValidateId(
            controllerId,
            model.Controllers,
            nameof(model.ControllerId));

        var allowedConnectionStatuses = new[]
        {
            "Online", "Offline", "Inactive", "Unassigned"
        };

        var allowedFreshnessStatuses = new[]
        {
            "Valid", "Stale", "Unknown"
        };

        if (!string.IsNullOrEmpty(connectionStatus) &&
            !allowedConnectionStatuses.Contains(connectionStatus))
        {
            ModelState.AddModelError(
                nameof(model.ConnectionStatus),
                "Некоректний статус зв'язку.");
        }

        if (!string.IsNullOrEmpty(stateFreshness) &&
            !allowedFreshnessStatuses.Contains(stateFreshness))
        {
            ModelState.AddModelError(
                nameof(model.StateFreshness),
                "Некоректний статус актуальності даних.");
        }

        if (model.Search?.Length > 300)
        {
            ModelState.AddModelError(
                nameof(model.Search),
                "Пошуковий запит не може перевищувати 300 символів.");
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        // Основний запит до SQL-представлення

        var query = _db.VwCurrentLuminaireStates
            .AsNoTracking();

        // Пошук за кодом, назвою та адресними даними

        if (!string.IsNullOrWhiteSpace(model.Search))
        {
            var term = model.Search!;

            query = query.Where(l =>
                l.DeviceCode.Contains(term) ||
                l.Name.Contains(term) ||
                (l.CityName != null &&
                    l.CityName.Contains(term)) ||
                (l.StreetName != null &&
                    l.StreetName.Contains(term)) ||
                (l.ZoneName != null &&
                    l.ZoneName.Contains(term)) ||
                (l.GroupName != null &&
                    l.GroupName.Contains(term)) ||
                (l.AddressHint != null &&
                    l.AddressHint.Contains(term)));
        }

        // Територіальна фільтрація

        if (cityId.HasValue)
        {
            query = query.Where(l => l.CityId == cityId);
        }

        if (streetId.HasValue)
        {
            if (streetId.Value == 0)
            {
                query = query.Where(l =>
                    l.AssignmentId != null &&
                    l.StreetId == null);
            }
            else
            {
                query = query.Where(l => l.StreetId == streetId);
            }
        }

        if (zoneId.HasValue)
        {
            query = query.Where(l => l.ZoneId == zoneId);
        }

        if (groupId.HasValue)
        {
            if (groupId.Value == 0)
            {
                query = query.Where(l =>
                    l.AssignmentId != null &&
                    l.GroupId == null);
            }
            else
            {
                query = query.Where(l => l.GroupId == groupId);
            }
        }

        if (controllerId.HasValue)
        {
            query = query.Where(l =>
                l.ControllerId == controllerId.Value);
        }

        // Фільтрація за станом

        if (!string.IsNullOrEmpty(connectionStatus))
        {
            query = query.Where(l =>
                l.ControllerConnectionStatus == connectionStatus);
        }

        if (!string.IsNullOrEmpty(stateFreshness))
        {
            query = query.Where(l =>
                l.StateFreshness == stateFreshness);
        }

        // Виконання сформованого SQL-запиту

        model.Luminaires = await query
            .OrderBy(l => l.DeviceCode)
            .ThenBy(l => l.LuminaireId)
            .ToListAsync();

        return View(model);
    }


    [HttpGet]
    public async Task<IActionResult> Details(int? id)
    {
        if (!ModelState.IsValid)
            return BadRequest();

        if (!id.HasValue || id.Value <= 0)
            return NotFound();

        var now = DateTime.UtcNow;

        // 1. Поточний стан світильника

        var state = await _db.VwCurrentLuminaireStates
            .AsNoTracking()
            .SingleOrDefaultAsync(l => l.LuminaireId == id.Value);

        if (state == null)
            return NotFound();

        // 2. Паспортні характеристики

        var luminaire = await _db.Luminaires
            .AsNoTracking()
            .Include(l => l.Device)
            .SingleOrDefaultAsync(l => l.DeviceId == id.Value);

        if (luminaire == null)
            return NotFound();

        var model = new LuminaireDetailsViewModel
        {
            State = state,
            Luminaire = luminaire
        };

        // 3. Поточна конфігурація та контролер

        if (state.AssignmentId.HasValue)
        {
            model.Configuration = await _db.LuminaireAssignments
                .AsNoTracking()
                .Where(a =>
                    a.AssignmentId == state.AssignmentId.Value &&
                    a.LuminaireId == id.Value)
                .Select(a => new LuminaireConfigurationViewModel
                {
                    AssignmentId = a.AssignmentId,
                    ControllerCode = a.Controller.Device.DeviceCode,
                    ControllerName = a.Controller.Device.Name,
                    FirmwareVersion = a.Controller.FirmwareVersion,
                    RatedPowerAtAssignmentW = a.RatedPowerAtAssignmentW,
                    LocationSource = a.LocationSource,
                    ValidFrom = a.ValidFrom,
                    ValidTo = a.ValidTo
                })
                .SingleOrDefaultAsync();
        }

        // 4. Призначений та фактично застосований профілі

        var profiles = await _db.LightingProfileVersions
            .AsNoTracking()
            .Where(p =>
                p.ProfileVersionId == state.AssignedProfileVersionId ||
                p.ProfileVersionId == state.LastAppliedProfileVersionId)
            .Select(p => new
            {
                p.ProfileVersionId,
                ProfileName = p.Profile.Name,
                p.VersionNumber
            })
            .ToListAsync();

        var assigned = profiles.FirstOrDefault(p =>
            p.ProfileVersionId == state.AssignedProfileVersionId);

        var applied = profiles.FirstOrDefault(p =>
            p.ProfileVersionId == state.LastAppliedProfileVersionId);

        model.AssignedProfile = assigned == null
            ? null
            : $"{assigned.ProfileName} (версія {assigned.VersionNumber})";

        model.AppliedProfile = applied == null
            ? null
            : $"{applied.ProfileName} (версія {applied.VersionNumber})";

        // 5. Датчики, прив'язані до світильника на поточний час

        model.Sensors = await _db.SensorAssignments.Supported()
            .AsNoTracking()
            .Where(a =>
                a.LuminaireId == id.Value &&
                a.ValidFrom <= now &&
                (a.ValidTo == null || a.ValidTo > now))
            .OrderBy(a => a.Sensor.SensorType.Code)
            .ThenBy(a => a.Sensor.Device.DeviceCode)
            .Select(a => new ConnectedSensorViewModel
            {
                SensorId = a.SensorId,
                SensorAssignmentId = a.SensorAssignmentId,
                DeviceCode = a.Sensor.Device.DeviceCode,
                Name = a.Sensor.Device.Name,
                TypeCode = a.Sensor.SensorType.Code,
                TypeName = a.Sensor.SensorType.Name,
                Unit = a.Sensor.SensorType.Unit,
                IsActive = a.Sensor.Device.IsActive,
                MinValue = a.Sensor.MinValue,
                MaxValue = a.Sensor.MaxValue,
                SamplingIntervalSeconds = a.Sensor.SamplingIntervalSeconds,
                ValidFrom = a.ValidFrom
            })
            .ToListAsync();

        // 6. Останнє зареєстроване вимірювання
        // для кожної поточної прив'язки датчика

        if (model.Sensors.Count > 0)
        {
            var assignmentIds = model.Sensors
                .Select(s => s.SensorAssignmentId)
                .ToList();

            var measurements = await _db.VwTelemetryDetails
                .AsNoTracking()
                .Where(t =>
                    t.LuminaireId == id.Value &&
                    assignmentIds.Contains(t.SensorAssignmentId))
                .Where(t => !_db.VwTelemetryDetails.Any(other =>
                    other.SensorAssignmentId == t.SensorAssignmentId &&
                    (
                        other.MeasuredAt > t.MeasuredAt ||
                        (
                            other.MeasuredAt == t.MeasuredAt &&
                            other.MessageId > t.MessageId
                        )
                    )))
                .ToListAsync();

            var measurementByAssignment = measurements
                .ToDictionary(t => t.SensorAssignmentId);

            foreach (var sensor in model.Sensors)
            {
                if (measurementByAssignment.TryGetValue(
                    sensor.SensorAssignmentId,
                    out var measurement))
                {
                    sensor.LastMeasurement = measurement;
                }
            }
        }

        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Devices(
        [FromQuery] string? controllerSearch,
        [FromQuery] string? sensorSearch,
        [FromQuery] int? sensorTypeId,
        [FromQuery] int? controllerId,
        [FromQuery] int? sensorId,
        [FromQuery] int? luminaireId)
    {
        var now = DateTime.UtcNow;
        var offlineThreshold = now.AddSeconds(-60);

        var model = new DevicesRegistryViewModel
        {
            ControllerSearch = controllerSearch?.Trim(),
            SensorSearch = sensorSearch?.Trim(),
            SensorTypeId = sensorTypeId,
            ControllerId = controllerId,
            SensorId = sensorId,
            LuminaireId = luminaireId
        };

        // 1. Довідник типів датчиків

        model.SensorTypes = await _db.SensorTypes.Supported()
            .AsNoTracking()
            .OrderBy(t => t.Name)
            .Select(t => new SelectListItem
            {
                Value = t.SensorTypeId.ToString(),
                Text = t.Name
            })
            .ToListAsync();

        // 2. Перевірка параметрів пошуку

        if (model.ControllerSearch?.Length > 300 ||
            model.SensorSearch?.Length > 300)
        {
            ModelState.AddModelError(
                "",
                "Пошуковий запит не може перевищувати 300 символів.");
        }

        if (sensorTypeId.HasValue &&
            !model.SensorTypes.Any(t =>
                t.Value == sensorTypeId.Value.ToString()))
        {
            ModelState.AddModelError(
                nameof(model.SensorTypeId),
                "Вибраний тип датчика не існує.");
        }

        if (controllerId.HasValue &&
    !(await _db.Controllers.AnyAsync(c =>
        c.DeviceId == controllerId.Value)))
        {
            ModelState.AddModelError(
                "",
                "Вибраний контролер не існує.");
        }

        if (sensorId.HasValue &&
            !(await _db.Sensors.Supported().AnyAsync(s =>
                s.DeviceId == sensorId.Value)))
        {
            ModelState.AddModelError(
                "",
                "Вибраний датчик не існує.");
        }

        if (luminaireId.HasValue &&
            !(await _db.Luminaires.AnyAsync(l =>
                l.DeviceId == luminaireId.Value)))
        {
            ModelState.AddModelError(
                "",
                "Вибраний світильник не існує.");
        }

        if (!ModelState.IsValid)
            return View(model);

        // 3. Реєстр контролерів

        var controllersQuery = _db.Controllers
            .AsNoTracking();

        if (!string.IsNullOrWhiteSpace(model.ControllerSearch))
        {
            var term = model.ControllerSearch!;

            controllersQuery = controllersQuery.Where(c =>
                c.Device.DeviceCode.Contains(term) ||
                c.Device.Name.Contains(term));
        }

        if (controllerId.HasValue)
        {
            controllersQuery = controllersQuery.Where(c =>
                c.DeviceId == controllerId.Value);
        }

        model.Controllers = await controllersQuery
            .OrderBy(c => c.Device.DeviceCode)
            .Select(c => new ControllerRegistryItem
            {
                DeviceId = c.DeviceId,
                DeviceCode = c.Device.DeviceCode,
                Name = c.Device.Name,
                FirmwareVersion = c.FirmwareVersion,
                IsActive = c.Device.IsActive,
                IsSimulated = c.Device.IsSimulated,
                LastSeenAt = c.LastSeenAt,
                CredentialRevokedAt = c.CredentialRevokedAt,

                ConnectionStatus =
                    c.Device.IsActive != true
                        ? "Inactive"
                        : c.CredentialRevokedAt != null ||
                          c.CredentialHash == null ||
                          c.LastSeenAt == null ||
                          c.LastSeenAt < offlineThreshold
                            ? "Offline"
                            : "Online",

                LuminaireCount = c.LuminaireAssignments
                    .Count(a =>
                        a.ValidFrom <= now &&
                        (a.ValidTo == null || a.ValidTo > now))
            })
            .ToListAsync();

        // 4. Чинні прив'язки датчиків

        var currentAssignments = _db.SensorAssignments
            .AsNoTracking()
            .Where(a =>
                a.ValidFrom <= now &&
                (a.ValidTo == null || a.ValidTo > now));

        // 5. Реєстр датчиків.
        // LEFT JOIN зберігає також неприв'язані датчики.

        var sensorsQuery =
            from sensor in _db.Sensors.Supported().AsNoTracking()

            join assignment in currentAssignments
                on sensor.DeviceId equals assignment.SensorId
                into assignmentGroup

            from assignment in assignmentGroup.DefaultIfEmpty()

            select new SensorRegistryItem
            {
                DeviceId = sensor.DeviceId,
                DeviceCode = sensor.Device.DeviceCode,
                Name = sensor.Device.Name,
                TypeCode = sensor.SensorType.Code,
                TypeName = sensor.SensorType.Name,
                Unit = sensor.SensorType.Unit,
                IsActive = sensor.Device.IsActive,
                IsSimulated = sensor.Device.IsSimulated,
                MinValue = sensor.MinValue,
                MaxValue = sensor.MaxValue,
                SamplingIntervalSeconds =
                    sensor.SamplingIntervalSeconds,

                SensorAssignmentId =
                    assignment == null
                        ? (long?)null
                        : assignment.SensorAssignmentId,

                LuminaireId =
                    assignment == null
                        ? (int?)null
                        : assignment.LuminaireId,

                LuminaireCode =
                    assignment == null
                        ? null
                        : assignment.Luminaire.Device.DeviceCode
            };

        // 6. Фільтрація датчиків

        if (!string.IsNullOrWhiteSpace(model.SensorSearch))
        {
            var term = model.SensorSearch!;

            sensorsQuery = sensorsQuery.Where(s =>
                s.DeviceCode.Contains(term) ||
                s.Name.Contains(term) ||
                s.TypeName.Contains(term) ||
                (s.LuminaireCode != null &&
                    s.LuminaireCode.Contains(term)));
        }

        if (sensorTypeId.HasValue)
        {
            var selectedType = sensorTypeId.Value;

            sensorsQuery = sensorsQuery.Where(s =>
                _db.Sensors.Any(original =>
                    original.DeviceId == s.DeviceId &&
                    original.SensorTypeId == selectedType));
        }

        if (sensorId.HasValue)
        {
            sensorsQuery = sensorsQuery.Where(s =>
                s.DeviceId == sensorId.Value);
        }

        if (luminaireId.HasValue)
        {
            sensorsQuery = sensorsQuery.Where(s =>
                s.LuminaireId == luminaireId.Value);
        }

        model.Sensors = await sensorsQuery
            .OrderBy(s => s.TypeCode)
            .ThenBy(s => s.DeviceCode)
            .ToListAsync();

        // 7. Останні вимірювання чинних прив'язок

        var assignmentIds = model.Sensors
            .Where(s => s.SensorAssignmentId.HasValue)
            .Select(s => s.SensorAssignmentId!.Value)
            .ToList();

        if (assignmentIds.Count > 0)
        {
            var measurements = await _db.VwTelemetryDetails
                .AsNoTracking()
                .Where(t =>
                    assignmentIds.Contains(t.SensorAssignmentId))
                .Where(t => !_db.VwTelemetryDetails.Any(other =>
                    other.SensorAssignmentId == t.SensorAssignmentId &&
                    (
                        other.MeasuredAt > t.MeasuredAt ||
                        (
                            other.MeasuredAt == t.MeasuredAt &&
                            other.MessageId > t.MessageId
                        )
                    )))
                .ToListAsync();

            var measurementByAssignment = measurements
                .ToDictionary(t => t.SensorAssignmentId);

            foreach (var sensor in model.Sensors)
            {
                if (sensor.SensorAssignmentId.HasValue &&
                    measurementByAssignment.TryGetValue(
                        sensor.SensorAssignmentId.Value,
                        out var measurement))
                {
                    sensor.LastMeasurement = measurement;
                }
            }
        }

        return View(model);
    }


    [HttpGet]
    public async Task<IActionResult> History(int id)
    {
        if (!ModelState.IsValid || id <= 0)
            return NotFound();

        var lamp = await _db.Luminaires
            .AsNoTracking()
            .Where(l => l.DeviceId == id)
            .Select(l => new
            {
                l.Device.DeviceCode,
                l.Device.Name
            })
            .SingleOrDefaultAsync();

        if (lamp == null)
            return NotFound();

        var model = new LuminaireHistoryViewModel
        {
            LuminaireId = id,
            DeviceCode = lamp.DeviceCode,
            DeviceName = lamp.Name
        };

        model.Items = await _db.LuminaireAssignments
            .AsNoTracking()
            .Where(a => a.LuminaireId == id)
            .OrderByDescending(a => a.ValidFrom)
            .ThenByDescending(a => a.AssignmentId)
            .Select(a => new LuminaireHistoryItem
            {
                AssignmentId = a.AssignmentId,
                ControllerId = a.ControllerId,
                AssignedBy = a.AssignedByUserId,
                EffectiveProfileVersionId = a.EffectiveProfileVersionId,
                ProfileId = a.EffectiveProfileVersion.ProfileId,
                IndividualProfileId = a.IndividualProfileId,
                Site = new Site(a.Zone.CityId,a.Zone.City.Name,a.Zone.StreetId,
                    a.Zone.Street == null ? null : a.Zone.Street.Name,a.ZoneId,a.Zone.Name,
                    a.GroupId,a.LightingGroup == null ? null : a.LightingGroup.Name),

                ControllerCode =
                    a.Controller.Device.DeviceCode,

                CityName = a.Zone.City.Name,

                StreetName = a.Zone.Street == null
                    ? null
                    : a.Zone.Street.Name,

                ZoneName = a.Zone.Name,

                GroupName = a.LightingGroup == null
                    ? null
                    : a.LightingGroup.Name,

                AddressHint = a.AddressHint,

                Latitude = a.Latitude,
                Longitude = a.Longitude,
                LocationSource = a.LocationSource,

                RatedPowerW = a.RatedPowerAtAssignmentW,

                ProfileName =
                    a.EffectiveProfileVersion.Profile.Name,

                ProfileVersionNumber =
                    a.EffectiveProfileVersion.VersionNumber,

                IndividualProfileName =
                    a.IndividualProfile == null
                        ? null
                        : a.IndividualProfile.Name,

                ValidFrom = a.ValidFrom,
                ValidTo = a.ValidTo
            })
            .ToListAsync();

        var keys = model.Items.SelectMany(x => x.Site.Keys()
            .Append(new("Device",x.ControllerId)).Append(new("LightingProfile",x.ProfileId)))
            .Append(new("Device",id)).Concat(model.Items.Select(a=>a.AssignedBy).OfType<Guid>().Select(NameKey.Person));
        ViewData["Replacements"] = await _db.Replacements(model.Items.Select(x => x.ControllerId)
            .Append(id).Distinct().ToArray());
        var history = await HistoryNames.Load(_db,keys);
        foreach (var row in model.Items)
        {
            string Name(string type, int key) => history.At(new(type,key),row.ValidFrom) ?? HistoryNames.Unknown;
            row.InitialLabels = row.Site.Caption(history,row.ValidFrom) +
                $" · {lamp.DeviceCode} — {Name("Device",id)} · {row.ControllerCode} — {Name("Device",row.ControllerId)}" +
                $" · профіль №{row.ProfileId} — {Name("LightingProfile",row.ProfileId)}" +
                (row.AssignedBy.HasValue ? $" · призначив(ла) {history.Employee(row.AssignedBy,row.ValidFrom)}" : "");
        }
        return View(model);
    }

}

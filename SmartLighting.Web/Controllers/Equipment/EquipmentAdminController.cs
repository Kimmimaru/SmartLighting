
using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Domain.Entities;
using SmartLighting.Infrastructure.Data;
using SmartLighting.Infrastructure.Identity;
using SmartLighting.Web.Models;

using ControllerDevice =
    SmartLighting.Domain.Entities.Controller;

namespace SmartLighting.Web.Controllers;

[Authorize(Roles = "Administrator")]
public class EquipmentAdminController :
    Microsoft.AspNetCore.Mvc.Controller
{
    private readonly SmartLightingDbContext _db;
    private readonly DomainAuditService _audit;
    private readonly ILogger<EquipmentAdminController> _logger;

    public EquipmentAdminController(
        SmartLightingDbContext db,
        DomainAuditService audit,
        ILogger<EquipmentAdminController> logger)
    {
        _db = db;
        _audit = audit;
        _logger = logger;
    }

    // 1. Допустимі типи пристроїв

    private static bool IsAllowedType(byte type)
    {
        return type is 1 or 2 or 3;
    }

    // 2. Завантаження пристрою та його підтипу

    private async Task<Device?> LoadDeviceAsync(int id)
    {
        return await _db.Devices.Supported()
            .Include(d => d.Controllers)
            .Include(d => d.Luminaires)
            .Include(d => d.Sensors)
            .AsSplitQuery()
            .SingleOrDefaultAsync(d => d.DeviceId == id);
    }

    private async Task FillOptionsAsync(
        DeviceFormViewModel model)
    {
        if (model.DeviceType != 3)
            return;

        model.SensorTypes = await _db.SensorTypes.Supported()
            .AsNoTracking()
            .OrderBy(t => t.Name)
            .Select(t => new SelectListItem
            {
                Value = t.SensorTypeId.ToString(),
                Text = t.Name + " (" + t.Unit + ")"
            })
            .ToListAsync();
    }

    // 3. Формування знімка пристрою
    // Секрети контролера сюди не включаються.

    private static object Snapshot(Device d)
    {
        var controller = d.Controllers.SingleOrDefault();
        var lamp = d.Luminaires.SingleOrDefault();
        var sensor = d.Sensors.SingleOrDefault();

        return new
        {
            d.DeviceId,
            d.DeviceType,
            d.DeviceCode,
            d.Name,
            d.SerialNumber,
            d.Model,
            d.IsSimulated,
            d.RegisteredAt,
            d.DeactivatedAt,

            IsActive = d.DeactivatedAt == null,

            FirmwareVersion = controller?.FirmwareVersion,

            RatedPowerW = lamp?.RatedPowerW,
            InstallationDate = lamp?.InstallationDate,

            SensorTypeId = sensor?.SensorTypeId,
            MinValue = sensor?.MinValue,
            MaxValue = sensor?.MaxValue,
            SamplingIntervalSeconds =
                sensor?.SamplingIntervalSeconds
        };
    }

    // 4. Контроль актуальності форми

    private static string MakeStamp(Device device)
    {
        var json = JsonSerializer.Serialize(Snapshot(device));

        return Convert.ToHexString(
            SHA256.HashData(
                Encoding.UTF8.GetBytes(json)));
    }

    private static string? DecimalText(decimal? value)
    {
        return value?.ToString(
            "0.######",
            CultureInfo.InvariantCulture);
    }

    private static DeviceFormViewModel ToForm(Device d)
    {
        var controller = d.Controllers.SingleOrDefault();
        var lamp = d.Luminaires.SingleOrDefault();
        var sensor = d.Sensors.SingleOrDefault();

        return new DeviceFormViewModel
        {
            Id = d.DeviceId,
            DeviceType = d.DeviceType,
            DeviceCode = d.DeviceCode,
            Name = d.Name,
            SerialNumber = d.SerialNumber,
            Model = d.Model,
            IsSimulated = d.IsSimulated,
            IsActive = d.DeactivatedAt == null,

            FirmwareVersion = controller?.FirmwareVersion,

            RatedPowerW = DecimalText(lamp?.RatedPowerW),
            InstallationDate = lamp?.InstallationDate,

            SensorTypeId = sensor?.SensorTypeId,
            MinValue = DecimalText(sensor?.MinValue),
            MaxValue = DecimalText(sensor?.MaxValue),

            Stamp = MakeStamp(d)
        };
    }

    // 5. Відкриття форми

    [HttpGet]
    public async Task<IActionResult> Edit(
        byte deviceType = 2,
        int id = 0)
    {
        if (!ModelState.IsValid || id < 0)
            return BadRequest();

        DeviceFormViewModel model;

        if (id == 0)
        {
            if (!IsAllowedType(deviceType))
                return BadRequest();

            model = new DeviceFormViewModel
            {
                DeviceType = deviceType,

                RatedPowerW = deviceType == 2
                    ? "100"
                    : null,

                MinValue = deviceType == 3
                    ? "0"
                    : null
            };
        }
        else
        {
            var device = await LoadDeviceAsync(id);

            if (device == null)
                return NotFound();

            model = ToForm(device);
        }

        await FillOptionsAsync(model);

        return View(model);
    }

    // 6. Валідація десяткових значень

    private decimal? ParseNumber(
        string? text,
        string field,
        decimal min,
        decimal max,
        int scale)
    {
        var normalized = text?.Trim().Replace(',', '.');

        if (!decimal.TryParse(
                normalized,
                NumberStyles.AllowLeadingSign |
                NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out var value) ||
            value < min ||
            value > max ||
            decimal.Round(value, scale) != value)
        {
            ModelState.AddModelError(
                field,
                (field=="MinValue" ? "Мінімум. " : field=="MaxValue" ? "Максимум. " : "Потужність. ") +
                $"Допустимі значення від {min} до {max}. " +
                $"Не більше {scale} десяткових знаків.");

            return null;
        }

        return value;
    }

    // 8. Створення або редагування пристрою

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(
        DeviceFormViewModel m)
    {
        if (!IsAllowedType(m.DeviceType) || m.Id < 0)
            return BadRequest();

        var isNew = m.Id == 0;

        m.Name = m.Name?.Trim() ?? "";
        m.DeviceCode = m.DeviceCode?.Trim() ?? "";
        m.Model = m.Model?.Trim();
        m.SerialNumber = m.SerialNumber?.Trim();
        m.FirmwareVersion = m.FirmwareVersion?.Trim();
        m.Reason = m.Reason?.Trim();

        await FillOptionsAsync(m);

        try
        {
            await using var transaction =
                await _db.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable);

            var device = isNew
                ? null
                : await LoadDeviceAsync(m.Id);

            if (!isNew && device == null)
                return NotFound();

            var previous = device == null
                ? null
                : Snapshot(device);

            var wasActive =
                device == null ||
                device.DeactivatedAt == null;

            m.IsActive=wasActive;
            ModelState.Remove(nameof(m.IsActive));
            // Захист незмінних характеристик

            if (device != null)
            {
                if (device.DeviceType != m.DeviceType)
                    return BadRequest();

                if (m.Stamp != MakeStamp(device))
                {
                    ViewData["EditConflict"] = true;

                    Response.StatusCode =
                        StatusCodes.Status409Conflict;

                    return View(m);
                }

                m.DeviceCode = device.DeviceCode;
                m.IsSimulated = device.IsSimulated;

                ModelState.Remove(nameof(m.DeviceCode));
                ModelState.Remove(nameof(m.IsSimulated));

                if (device.DeviceType == 3)
                {
                    if (m.SensorTypeId.HasValue && m.SensorTypeId != device.Sensors.Single().SensorTypeId)
                        return BadRequest("Не можна змінювати тип зареєстрованого датчика.");
                    m.SensorTypeId =
                        device.Sensors.Single().SensorTypeId;

                    ModelState.Remove(nameof(m.SensorTypeId));
                }
            }
            else
            {
                m.IsActive = true;
                ModelState.Remove(nameof(m.IsActive));
            }

            if (string.IsNullOrWhiteSpace(m.Name))
            {
                ModelState.AddModelError(
                    nameof(m.Name),
                    "Вкажіть назву пристрою.");
            }

            if (string.IsNullOrWhiteSpace(m.DeviceCode))
            {
                ModelState.AddModelError(
                    nameof(m.DeviceCode),
                    "Вкажіть код пристрою.");
            }

            // Унікальність коду для всіх типів обладнання

            if (await _db.Devices.AnyAsync(d =>
                d.DeviceId != m.Id &&
                d.DeviceCode == m.DeviceCode))
            {
                ModelState.AddModelError(
                    nameof(m.DeviceCode),
                    "Пристрій із таким кодом уже існує.");
            }

            decimal? ratedPower = null;
            decimal? minValue = null;
            decimal? maxValue = null;

            // Перевірка характеристик світильника

            if (m.DeviceType == 2)
            {
                ratedPower = ParseNumber(
                    m.RatedPowerW,
                    nameof(m.RatedPowerW),
                    0.001m,
                    9999999.999m,
                    3);

                if (device != null &&
                    ratedPower.HasValue)
                {
                    var lamp = device.Luminaires.Single();

                    if (lamp.RatedPowerW != ratedPower.Value &&
                        await _db.LuminaireAssignments.AnyAsync(a =>
                            a.LuminaireId == m.Id &&
                            (a.ValidTo == null ||
                             a.ValidTo > DateTime.UtcNow)))
                    {
                        ModelState.AddModelError(
                            nameof(m.RatedPowerW),
                            "Зміна потужності прив'язаного " +
                            "світильника потребує нової конфігурації.");
                    }
                }
            }

            // Перевірка характеристик датчика

            if (m.DeviceType == 3)
            {
                var sensorType = m.SensorTypeId.HasValue
                    ? await _db.SensorTypes.Supported()
                        .AsNoTracking()
                        .SingleOrDefaultAsync(t =>
                            t.SensorTypeId == m.SensorTypeId.Value)
                    : null;

                if (sensorType == null)
                {
                    ModelState.AddModelError(
                        nameof(m.SensorTypeId),
                        "Оберіть датчик освітленості (LUX) або руху (MOTION).");
                }

                minValue = ParseNumber(
                    m.MinValue,
                    nameof(m.MinValue),
                    0m,
                    9999999999999.999999m,
                    6);

                maxValue = ParseNumber(
                    m.MaxValue,
                    nameof(m.MaxValue),
                    0m,
                    9999999999999.999999m,
                    6);

                if (minValue.HasValue &&
                    maxValue.HasValue &&
                    maxValue.Value <= minValue.Value)
                {
                    ModelState.AddModelError(
                        nameof(m.MaxValue),
                        "Максимум повинен бути більшим за мінімум.");
                }

                if (sensorType?.Code == "MOTION" &&
                    (minValue != 0m || maxValue != 1m))
                {
                    ModelState.AddModelError(
                        "",
                        "Для датчика руху діапазон має бути 0–1.");
                }

                if (device != null)
                {
                    var sensor = device.Sensors.Single();

                    var parametersChanged =
                        sensor.MinValue != minValue ||
                        sensor.MaxValue != maxValue;

                    if (parametersChanged &&
                        await _db.SensorAssignments.AnyAsync(a =>
                            a.SensorId == m.Id))
                    {
                        ModelState.AddModelError(
                            "",
                            "Датчик має історію прив'язок. " +
                            "Зміна діапазону " +
                            "потребує окремої процедури.");
                    }
                }
            }

            var now = DateTime.UtcNow;

            if (!ModelState.IsValid)
                return View(m);

            // Створення Devices

            if (isNew)
            {
                device = new Device
                {
                    DeviceType = m.DeviceType,
                    DeviceCode = m.DeviceCode,
                    IsSimulated = m.IsSimulated,
                    RegisteredAt = now
                };

                _db.Devices.Add(device);
            }

            device!.Name = m.Name;
            device.SerialNumber = m.SerialNumber;
            device.Model = m.Model;

            await _db.SaveChangesAsync();

            // Створення або редагування підтипу

            switch (m.DeviceType)
            {
                case 1:
                    {
                        var controller = isNew
                            ? new ControllerDevice
                            {
                                DeviceId = device.DeviceId,
                                DeviceType = 1,
                                Device = device
                            }
                            : device.Controllers.Single();

                        controller.FirmwareVersion =
                            m.FirmwareVersion;

                        if (isNew)
                            _db.Controllers.Add(controller);

                        break;
                    }

                case 2:
                    {
                        var lamp = isNew
                            ? new Luminaire
                            {
                                DeviceId = device.DeviceId,
                                DeviceType = 2,
                                Device = device,
                                LastCommandVersion = 0
                            }
                            : device.Luminaires.Single();

                        lamp.RatedPowerW = ratedPower!.Value;
                        lamp.InstallationDate = m.InstallationDate;

                        if (isNew)
                            _db.Luminaires.Add(lamp);

                        break;
                    }

                case 3:
                    {
                        var sensor = isNew
                            ? new Sensor
                            {
                                DeviceId = device.DeviceId,
                                DeviceType = 3,
                                Device = device,
                                SensorTypeId = m.SensorTypeId!.Value
                            }
                            : device.Sensors.Single();

                        sensor.MinValue = minValue!.Value;
                        sensor.MaxValue = maxValue!.Value;

                        // Для нового датчика діє DF_Sensors_Interval (10 с).
                        // Під час редагування зберігається паспортне значення з БД.
                        if (isNew)
                            _db.Sensors.Add(sensor);

                        break;
                    }
            }

            await _db.SaveChangesAsync();

            // Аудит

            var action = isNew ? "DeviceCreated" : "DeviceUpdated";

            _audit.AddForPrincipal(
                User,
                action,
                "Device",
                device.DeviceId.ToString(),
                previousValues: previous,
                newValues: Snapshot(device),
                reason: m.Reason);

            await _db.SaveChangesAsync();

            await transaction.CommitAsync();

            TempData["Success"] =
                "Зміни обладнання успішно збережено.";

            return RedirectToAction(
                nameof(Edit),
                new { id = device.DeviceId });
        }
        catch (Exception ex) when (
            ex is DbUpdateException ||
            ex is Microsoft.Data.SqlClient.SqlException)
        {
            _logger.LogError(
                ex,
                "Equipment operation failed.");

            _db.ChangeTracker.Clear();

            ModelState.AddModelError(
                "",
                "Не вдалося зберегти пристрій. " +
                "Перевірте дані та повторіть спробу.");

            return View(m);
        }
    }
}

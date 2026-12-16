
using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Domain.Entities;
using SmartLighting.Infrastructure.Data;
using SmartLighting.Infrastructure.Identity;
using SmartLighting.Web.Models;

namespace SmartLighting.Web.Controllers;

[Authorize(Roles = "Administrator")]
public class TerritoriesController :
    Microsoft.AspNetCore.Mvc.Controller
{
    private readonly SmartLightingDbContext _db;
    private readonly DomainAuditService _audit;
    private readonly ILogger<TerritoriesController> _logger;

    public TerritoriesController(
        SmartLightingDbContext db,
        DomainAuditService audit,
        ILogger<TerritoriesController> logger)
    {
        _db = db;
        _audit = audit;
        _logger = logger;
    }

    private static bool IsAllowedKind(string? kind)
    {
        return kind is "City" or "Street" or "Zone" or "Group";
    }

    // 1. Перегляд довідників

    [HttpGet]
    public async Task<IActionResult> Index(
        string kind = "City")
    {
        if (!IsAllowedKind(kind))
            return BadRequest();

        var model = new TerritoryIndexViewModel
        {
            Kind = kind
        };

        switch (kind)
        {
            case "City":
                model.Items = await _db.Cities
                    .AsNoTracking()
                    .OrderBy(c => c.Name)
                    .Select(c => new TerritoryListItem
                    {
                        Id = c.CityId,
                        Name = c.Name,
                        Parent = c.Region,
                        Details = c.CountryCode + " / " + c.TimeZoneId,
                        IsActive = c.IsActive
                    })
                    .ToListAsync();
                break;

            case "Street":
                model.Items = await _db.Streets
                    .AsNoTracking()
                    .OrderBy(s => s.City.Name)
                    .ThenBy(s => s.Name)
                    .Select(s => new TerritoryListItem
                    {
                        Id = s.StreetId,
                        Name = s.Name,
                        Parent = s.City.Name,
                        IsActive = s.IsActive
                    })
                    .ToListAsync();
                break;

            case "Zone":
                model.Items = await _db.Zones
                    .AsNoTracking()
                    .OrderBy(z => z.City.Name)
                    .ThenBy(z => z.Name)
                    .Select(z => new TerritoryListItem
                    {
                        Id = z.ZoneId,
                        Name = z.Name,
                        Parent = z.City.Name + " — " +
                            (z.Street == null
                                ? "Без вулиці"
                                : z.Street.Name),
                        Details = z.AddressHint,
                        IsActive = z.IsActive
                    })
                    .ToListAsync();
                break;

            case "Group":
                model.Items = await _db.LightingGroups
                    .AsNoTracking()
                    .OrderBy(g => g.Zone.Name)
                    .ThenBy(g => g.Name)
                    .Select(g => new TerritoryListItem
                    {
                        Id = g.GroupId,
                        Name = g.Name,
                        Parent = g.Zone.Name,
                        Details = g.Description,
                        IsActive = g.IsActive
                    })
                    .ToListAsync();
                break;
        }

        return View(model);
    }

    // 2. Завантаження об'єкта за типом та ID

    private async Task<object?> FindEntityAsync(
        string kind,
        int id, bool forUpdate = false)
    {
        // Другий POST чекає завершення першого до читання версії.
        if (forUpdate)
            return kind switch
            {
                "City" => await _db.Cities.FromSql($"SELECT * FROM dbo.Cities WITH (UPDLOCK,HOLDLOCK) WHERE CityId={id}").SingleOrDefaultAsync(),
                "Street" => await _db.Streets.FromSql($"SELECT * FROM dbo.Streets WITH (UPDLOCK,HOLDLOCK) WHERE StreetId={id}").SingleOrDefaultAsync(),
                "Zone" => await _db.Zones.FromSql($"SELECT * FROM dbo.Zones WITH (UPDLOCK,HOLDLOCK) WHERE ZoneId={id}").SingleOrDefaultAsync(),
                "Group" => await _db.LightingGroups.FromSql($"SELECT * FROM dbo.LightingGroups WITH (UPDLOCK,HOLDLOCK) WHERE GroupId={id}").SingleOrDefaultAsync(),
                _ => null
            };
        switch (kind)
        {
            case "City":
                return await _db.Cities.FindAsync(id);

            case "Street":
                return await _db.Streets.FindAsync(id);

            case "Zone":
                return await _db.Zones.FindAsync(id);

            case "Group":
                return await _db.LightingGroups.FindAsync(id);

            default:
                return null;
        }
    }

    private static readonly byte[] StampKey = RandomNumberGenerator.GetBytes(32);

    internal static string MakeStamp(object entity, long revision) =>
        Convert.ToHexString(HMACSHA256.HashData(StampKey,
            JsonSerializer.SerializeToUtf8Bytes(new { Value = Snapshot(entity), revision })));

    // Історія відрізняє також повторне збереження тих самих значень
    // та цикл деактивації й відновлення через батьківський об’єкт.
    private async Task<string> StampAsync(object entity, string kind, int id)
    {
        var type = kind == "Group" ? "LightingGroup" : kind;
        var revision = await _db.Database.SqlQuery<long>($"""
            SELECT COALESCE(MAX(a.AuditId),0) AS [Value]
            FROM dbo.AuditLogs a WITH (READCOMMITTED)
            WHERE a.Result='Success' AND (
                (a.EntityType={type} AND a.EntityId={id.ToString()} AND a.Action IN ('TerritoryCreated','TerritoryUpdated'))
                OR (a.Action IN ('CascadeDeactivated','CascadeRestored') AND EXISTS (
                    SELECT 1 FROM OPENJSON(a.NewValues,'$.Changes')
                    WITH (Kind nvarchar(32) '$.After.Key.Kind', Id int '$.After.Key.Id') x
                    WHERE x.Kind={kind} AND x.Id={id})))
            """).SingleAsync();
        return MakeStamp(entity, revision);
    }

    // 3. Перетворення сутності на модель форми

    private static TerritoryFormViewModel ToForm(object entity)
    {
        return entity switch
        {
            City c => new TerritoryFormViewModel
            {
                Kind = "City",
                Id = c.CityId,
                Name = c.Name,
                Region = c.Region,
                CountryCode = c.CountryCode,
                TimeZoneId = c.TimeZoneId,
                IsActive = c.IsActive
            },

            Street s => new TerritoryFormViewModel
            {
                Kind = "Street",
                Id = s.StreetId,
                Name = s.Name,
                CityId = s.CityId,
                IsActive = s.IsActive
            },

            Zone z => new TerritoryFormViewModel
            {
                Kind = "Zone",
                Id = z.ZoneId,
                Name = z.Name,
                CityId = z.CityId,
                StreetId = z.StreetId,
                AddressHint = z.AddressHint,
                Description = z.Description,

                CenterLatitude = z.CenterLatitude?.ToString(
                    "0.######", CultureInfo.InvariantCulture),

                CenterLongitude = z.CenterLongitude?.ToString(
                    "0.######", CultureInfo.InvariantCulture),

                IsActive = z.IsActive
            },

            LightingGroup g => new TerritoryFormViewModel
            {
                Kind = "Group",
                Id = g.GroupId,
                Name = g.Name,
                ZoneId = g.ZoneId,
                Description = g.Description,
                IsActive = g.IsActive
            },

            _ => throw new InvalidOperationException(
                "Unsupported territory entity.")
        };
    }

    // 4. Довідники для випадаючих списків

    private async Task FillOptionsAsync(
        TerritoryFormViewModel model)
    {
        if (model.Kind is "Street" or "Zone")
        {
            model.Cities = await _db.Cities
                .AsNoTracking()
                .OrderBy(c => c.Name)
                .Select(c => new SelectListItem
                {
                    Value = c.CityId.ToString(),
                    Text = c.Name +
                        (c.IsActive ? "" : " (неактивне)")
                })
                .ToListAsync();
        }

        if (model.Kind == "Zone")
        {
            model.Streets = await _db.Streets
                .AsNoTracking()
                .OrderBy(s => s.City.Name)
                .ThenBy(s => s.Name)
                .Select(s => new SelectListItem
                {
                    Value = s.StreetId.ToString(),
                    Text = s.City.Name + " — " + s.Name +
                        (s.IsActive ? "" : " (неактивна)")
                })
                .ToListAsync();
        }

        if (model.Kind == "Group")
        {
            model.Zones = await _db.Zones
                .AsNoTracking()
                .OrderBy(z => z.City.Name)
                .ThenBy(z => z.Name)
                .Select(z => new SelectListItem
                {
                    Value = z.ZoneId.ToString(),
                    Text = z.City.Name + " — " + z.Name +
                        (z.IsActive ? "" : " (неактивна)")
                })
                .ToListAsync();
        }
    }

    // 5. Відкриття форми створення або редагування

    [HttpGet, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Edit(
        string kind = "City",
        int id = 0)
    {
        if (!ModelState.IsValid ||
            !IsAllowedKind(kind) ||
            id < 0)
        {
            return BadRequest();
        }

        TerritoryFormViewModel model;

        if (id == 0)
        {
            model = new TerritoryFormViewModel
            {
                Kind = kind
            };
        }
        else
        {
            await using var read = await _db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead);
            var entity = await FindEntityAsync(kind, id);

            if (entity == null)
                return NotFound();

            model = ToForm(entity);
            model.Stamp = await StampAsync(entity, kind, id);
            await read.CommitAsync();
        }

        await FillOptionsAsync(model);

        return View(model);
    }

    // 6. Перевірка координат

    private decimal? ParseCoordinate(
        string? text,
        decimal limit,
        string field)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var normalized = text.Trim().Replace(',', '.');

        var valid = decimal.TryParse(
            normalized,
            NumberStyles.AllowLeadingSign |
            NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out var value);

        if (!valid ||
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

    // 7. Бізнес-правила та унікальність

    private async Task ValidateTerritoryAsync(
        TerritoryFormViewModel m)
    {
        if (string.IsNullOrWhiteSpace(m.Name))
        {
            ModelState.AddModelError(
                nameof(m.Name),
                "Вкажіть назву.");
        }

        int maxLength =
            m.Kind is "City" or "Group" ? 150 : 200;

        if (m.Name.Length > maxLength)
        {
            ModelState.AddModelError(
                nameof(m.Name),
                $"Максимальна довжина назви — {maxLength} символів.");
        }

        if (m.Kind == "City")
        {
            if (string.IsNullOrWhiteSpace(m.Region))
            {
                ModelState.AddModelError(
                    nameof(m.Region),
                    "Вкажіть регіон.");
            }

            if (m.CountryCode == null ||
                m.CountryCode.Length != 2 ||
                !m.CountryCode.All(c => c >= 'A' && c <= 'Z'))
            {
                ModelState.AddModelError(
                    nameof(m.CountryCode),
                    "Вкажіть дволітерний код країни, наприклад UA.");
            }

            try
            {
                TimeZoneInfo.FindSystemTimeZoneById(
                    m.TimeZoneId ?? "");
            }
            catch (Exception ex) when (
                ex is TimeZoneNotFoundException ||
                ex is InvalidTimeZoneException ||
                ex is ArgumentException)
            {
                ModelState.AddModelError(
                    nameof(m.TimeZoneId),
                    "Невідомий ідентифікатор часового поясу.");
            }

            if (await _db.Cities.AnyAsync(c =>
                c.CityId != m.Id &&
                c.CountryCode == m.CountryCode &&
                c.Region == m.Region &&
                c.Name == m.Name))
            {
                ModelState.AddModelError(
                    nameof(m.Name),
                    "Таке місто вже існує.");
            }
        }

        if (m.Kind is "Street" or "Zone")
        {
            var validCity = m.CityId.HasValue &&
                await _db.Cities.AnyAsync(c =>
                    c.CityId == m.CityId.Value &&
                    (!m.IsActive || c.IsActive));

            if (!validCity)
            {
                ModelState.AddModelError(
                    nameof(m.CityId),
                    "Оберіть наявне активне місто.");
            }
        }

        if (m.Kind == "Street")
        {
            if (await _db.Streets.AnyAsync(s =>
                s.StreetId != m.Id &&
                s.CityId == m.CityId &&
                s.Name == m.Name))
            {
                ModelState.AddModelError(
                    nameof(m.Name),
                    "Така вулиця вже існує в цьому місті.");
            }
        }

        if (m.Kind == "Zone")
        {
            if (m.StreetId.HasValue)
            {
                var validStreet = await _db.Streets.AnyAsync(s =>
                    s.StreetId == m.StreetId.Value &&
                    s.CityId == m.CityId &&
                    (!m.IsActive || s.IsActive));

                if (!validStreet)
                {
                    ModelState.AddModelError(
                        nameof(m.StreetId),
                        "Оберіть активну вулицю вибраного міста.");
                }
            }

            if (await _db.Zones.AnyAsync(z =>
                z.ZoneId != m.Id &&
                z.CityId == m.CityId &&
                z.Name == m.Name))
            {
                ModelState.AddModelError(
                    nameof(m.Name),
                    "Така ділянка вже існує в цьому місті.");
            }
        }

        if (m.Kind == "Group")
        {
            var validZone = m.ZoneId.HasValue &&
                await _db.Zones.AnyAsync(z =>
                    z.ZoneId == m.ZoneId.Value &&
                    (!m.IsActive || z.IsActive));

            if (!validZone)
            {
                ModelState.AddModelError(
                    nameof(m.ZoneId),
                    "Оберіть наявну активну ділянку.");
            }

            if (await _db.LightingGroups.AnyAsync(g =>
                g.GroupId != m.Id &&
                g.ZoneId == m.ZoneId &&
                g.Name == m.Name))
            {
                ModelState.AddModelError(
                    nameof(m.Name),
                    "Така група вже існує на цій ділянці.");
            }
        }
    }

    // 9. Знімок значень для журналу аудиту

    private static object Snapshot(object entity)
    {
        return entity switch
        {
            City c => new
            {
                c.CityId,
                c.Name,
                c.Region,
                c.CountryCode,
                c.TimeZoneId,
                c.IsActive
            },

            Street s => new
            {
                s.StreetId,
                s.CityId,
                s.Name,
                s.IsActive
            },

            Zone z => new
            {
                z.ZoneId,
                z.CityId,
                z.StreetId,
                z.Name,
                z.AddressHint,
                z.Description,
                z.CenterLatitude,
                z.CenterLongitude,
                z.IsActive
            },

            LightingGroup g => new
            {
                g.GroupId,
                g.ZoneId,
                g.ProfileId,
                g.Name,
                g.Description,
                g.IsActive
            },

            _ => throw new InvalidOperationException()
        };
    }

    // 10. Перенесення дозволених значень у сутність

    private static void ApplyValues(
        object entity,
        TerritoryFormViewModel m,
        decimal? latitude,
        decimal? longitude)
    {
        switch (entity)
        {
            case City c:
                c.Name = m.Name;
                c.Region = m.Region!;
                c.CountryCode = m.CountryCode!;
                c.TimeZoneId = m.TimeZoneId!;
                c.IsActive = m.IsActive;
                break;

            case Street s:
                s.Name = m.Name;
                s.CityId = m.CityId!.Value;
                s.IsActive = m.IsActive;
                break;

            case Zone z:
                z.Name = m.Name;
                z.CityId = m.CityId!.Value;
                z.StreetId = m.StreetId;
                z.AddressHint = m.AddressHint;
                z.Description = m.Description;
                z.CenterLatitude = latitude;
                z.CenterLongitude = longitude;
                z.IsActive = m.IsActive;
                break;

            case LightingGroup g:
                g.Name = m.Name;
                g.ZoneId = m.ZoneId!.Value;
                g.Description = m.Description;
                g.IsActive = m.IsActive;
                break;
        }
    }

    // 11. Створення та редагування в транзакції

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(
        TerritoryFormViewModel m)
    {
        if (!IsAllowedKind(m.Kind) || m.Id < 0 || (m.Id == 0 && m.Stamp != null))
            return BadRequest();

        m.Name = m.Name?.Trim() ?? "";
        m.Region = m.Region?.Trim();
        m.CountryCode = m.CountryCode?.Trim().ToUpperInvariant();
        m.TimeZoneId = m.TimeZoneId?.Trim();
        m.AddressHint = m.AddressHint?.Trim();
        m.Description = m.Description?.Trim();

        var isNew = m.Id == 0;

        try
        {
            await using var transaction =
                await _db.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable);

            object? entity = isNew
                ? null
                : await FindEntityAsync(m.Kind, m.Id, forUpdate: true);

            if (!isNew && (entity == null || m.Stamp != await StampAsync(entity, m.Kind, m.Id)))
            {
                await transaction.RollbackAsync();
                Response.StatusCode = StatusCodes.Status409Conflict;
                ViewData["EditConflict"] = true;
                if (entity != null)
                {
                    var current = ToForm(entity);
                    ViewData["Current"] = current;
                    m.CityId = current.CityId;
                    m.StreetId = current.StreetId;
                    m.ZoneId = current.ZoneId;
                }
                await FillOptionsAsync(m);
                return View(m);
            }

            object? previous = entity == null
                ? null
                : Snapshot(entity);

            TerritoryFormViewModel? old = entity == null
                ? null
                : ToForm(entity);

            if (old != null)
            {
                // Географічну належність наявних
                // записів не дозволяємо змінювати.

                m.CityId = old.CityId;
                m.StreetId = old.StreetId;
                m.ZoneId = old.ZoneId;

                ModelState.Remove(nameof(m.CityId));
                ModelState.Remove(nameof(m.StreetId));
                ModelState.Remove(nameof(m.ZoneId));
            }
            else
            {
                // Нові записи створюються активними.
                m.IsActive = true;
                ModelState.Remove(nameof(m.IsActive));
            }

            m.IsActive=old?.IsActive ?? true;
            ModelState.Remove(nameof(m.IsActive));
            await ValidateTerritoryAsync(m);

            decimal? latitude = null;
            decimal? longitude = null;

            if (m.Kind == "Zone")
            {
                latitude = ParseCoordinate(
                    m.CenterLatitude,
                    90,
                    nameof(m.CenterLatitude));

                longitude = ParseCoordinate(
                    m.CenterLongitude,
                    180,
                    nameof(m.CenterLongitude));

                if (latitude.HasValue != longitude.HasValue)
                {
                    ModelState.AddModelError(
                        "",
                        "Вкажіть обидві координати або залиште обидві порожніми.");
                }
            }

            // Часовий пояс впливає на резервні розклади.
            // Не змінюємо його для міста з історією
            // конфігурацій обладнання.

            if (entity is City city &&
                city.TimeZoneId != m.TimeZoneId &&
                await _db.LuminaireAssignments.AnyAsync(a =>
                    a.Zone.CityId == city.CityId))
            {
                ModelState.AddModelError(
                    nameof(m.TimeZoneId),
                    "Не можна змінювати часовий пояс міста, " +
                    "яке має історію прив'язок обладнання.");
            }

            if (!ModelState.IsValid)
            {
                await transaction.RollbackAsync();
                await FillOptionsAsync(m);
                return View(m);
            }

            if (isNew)
            {
                entity = m.Kind switch
                {
                    "City" => new City(),
                    "Street" => new Street(),
                    "Zone" => new Zone(),
                    "Group" => new LightingGroup(),
                    _ => throw new InvalidOperationException()
                };
            }

            ApplyValues(
                entity!,
                m,
                latitude,
                longitude);

            if (isNew)
                _db.Add(entity!);

            // Зберігаємо сутність та отримуємо її ID.

            await _db.SaveChangesAsync();

            var saved = ToForm(entity!);

            string action = isNew ? "TerritoryCreated" : "TerritoryUpdated";

            _audit.AddForPrincipal(
                User,
                action,
                m.Kind == "Group"
                    ? "LightingGroup"
                    : m.Kind,
                saved.Id.ToString(),
                previousValues: previous,
                newValues: Snapshot(entity!));

            // Аудит зберігається в тій самій транзакції.

            await _db.SaveChangesAsync();

            await transaction.CommitAsync();

            TempData["Success"] =
                "Зміни успішно збережено.";

            return RedirectToAction(
                nameof(Index),
                new { kind = m.Kind });
        }
        catch (Exception ex) when (
            ex is DbUpdateException ||
            ex is Microsoft.Data.SqlClient.SqlException)
        {
            _logger.LogError(
                ex,
                "Territory operation failed.");

            _db.ChangeTracker.Clear();

            ModelState.AddModelError(
                "",
                "Не вдалося зберегти зміни. " +
                "Перевірте дані та повторіть спробу.");

            await FillOptionsAsync(m);

            return View(m);
        }
    }
}

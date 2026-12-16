using SmartLighting.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Infrastructure.Data;
using SmartLighting.Infrastructure.History;
using SmartLighting.Web.Models;

namespace SmartLighting.Web.Controllers;

[Authorize(Roles = "Administrator")]
public class AuditController : Controller
{
    private readonly SmartLightingDbContext _db;
    private readonly SmartLightingIdentityDbContext _identityDb;

    public AuditController(
        SmartLightingDbContext db,
        SmartLightingIdentityDbContext identityDb)
    {
        _db = db;
        _identityDb = identityDb;
    }

    [HttpGet]
    public async Task<IActionResult> Index(
        [FromQuery] Guid? userId,
        [FromQuery] string? eventAction,
        [FromQuery] string? result,
        [FromQuery] DateTime? fromLocal,
        [FromQuery] DateTime? toLocal,
        [FromQuery] string? search, [FromQuery] int page = 1)
    {
        var query = _db.AuditLogs.AsNoTracking();

        page = Math.Clamp(page,1,100000);
        if (!string.IsNullOrWhiteSpace(search))
        {
            search=search.Trim();
            var codes=AuditText.Matches(search);
            long number=long.TryParse(search.TrimStart('№','#',' '),out var parsed)?parsed:-1;
            var entityNumber=number.ToString();
            query=query.Where(a=>a.AuditId==number || codes.Contains(a.Action) ||
                (a.EntityType!=null && codes.Contains(a.EntityType)) || codes.Contains(a.Result) ||
                a.EntityId==entityNumber || a.Action.Contains(search) ||
                (a.EntityType!=null && a.EntityType.Contains(search)) ||
                (a.EntityId!=null && a.EntityId.Contains(search)));
        }
        if (userId.HasValue)
        {
            query = query.Where(a => a.UserId == userId);
        }

        if (!string.IsNullOrWhiteSpace(eventAction))
        {
            query = query.Where(a => a.Action == eventAction);
        }

        if (!string.IsNullOrWhiteSpace(result))
        {
            query = query.Where(a => a.Result == result);
        }

        if (fromLocal.HasValue)
        {
            if (KyivTime.TryUtc(fromLocal.Value, out var start))
                query = query.Where(a => a.CreatedAt >= start);
            else ModelState.AddModelError(nameof(fromLocal), KyivTime.Invalid);
        }

        if (toLocal.HasValue)
        {
            if (KyivTime.TryUtc(toLocal.Value, out var end))
                query = query.Where(a => a.CreatedAt < end);
            else ModelState.AddModelError(nameof(toLocal), KyivTime.Invalid);
        }

        if (fromLocal.HasValue &&
            toLocal.HasValue &&
            fromLocal.Value >= toLocal.Value)
        {
            ModelState.AddModelError(
                string.Empty,
                "Некоректно задано період.");
        }

        var model = new AuditIndexViewModel
        {
            UserId = userId, Search=search, Page=page,
            EventAction = eventAction,
            Result = result,
            FromLocal = fromLocal,
            ToLocal = toLocal,

            Records = ModelState.IsValid
                ? await query
                    .OrderByDescending(a => a.CreatedAt)
                    .ThenByDescending(a => a.AuditId)
                    .Skip((page-1)*30).Take(31)
                    .ToListAsync()
                : new List<SmartLighting.Domain.Entities.AuditLog>(),

            Users = await _identityDb.Users
                .AsNoTracking()
                .OrderBy(u => u.UserName)
                .ToDictionaryAsync(
                    u => u.Id,
                    u => u.UserName ?? ""),

            Actions = await _db.AuditLogs
                .Select(a => a.Action)
                .Distinct()
                .OrderBy(a => a)
                .ToListAsync()
        };

        model.More=model.Records.Count>30;
        model.Records=model.Records.Take(30).ToList();
        model.Names = await HistoryNames.Load(_db, model.Records.Select(x => x.UserId)
            .OfType<Guid>().Select(NameKey.Person));
        return View(model);
    }
}

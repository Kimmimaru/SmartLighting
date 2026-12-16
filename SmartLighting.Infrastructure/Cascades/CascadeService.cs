using System.Data;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Application.Cascades;
using SmartLighting.Domain.Entities;
using SmartLighting.Infrastructure.Data;
using SmartLighting.Infrastructure.Identity;

namespace SmartLighting.Infrastructure.Cascades;

public sealed class CascadeService(SmartLightingDbContext db, DomainAuditService audit) : ICascadeService
{
    public async Task<Catalog> ListAsync(Target? root)
    {
        var items = await CascadeGraph.ItemsAsync(db);
        if (root is not Target key) return new(items.Values.ToList(), []);
        if (!items.TryGetValue(key, out var item)) return new([], []);
        return new([item], await new CascadeHistory(db).SourcesAsync(key));
    }

    public async Task<CascadePlan> PreviewAsync(CascadeRequest request)
    {
        if (!request.Valid) throw new ArgumentException("Некоректні параметри каскаду.");
        var items = await CascadeGraph.ItemsAsync(db);
        if (!items.ContainsKey(request.Root)) throw new KeyNotFoundException();

        var lamps = await db.LuminaireAssignments.AsNoTracking().OrderBy(l => l.AssignmentId)
            .Select(l => new LampLink(l.AssignmentId, l.LuminaireId, l.ControllerId, l.ZoneId,
                l.GroupId, l.IndividualProfileId, l.EffectiveProfileVersionId, l.RatedPowerAtAssignmentW,
                l.Latitude, l.Longitude, l.AddressHint, l.LocationSource, l.ValidFrom, l.ValidTo)).ToListAsync();
        var sensors = await db.SensorAssignments.AsNoTracking().OrderBy(s => s.SensorAssignmentId)
            .Select(s => new SensorLink(s.SensorAssignmentId, s.SensorId, s.LuminaireId,
                s.ValidFrom, s.ValidTo)).ToListAsync();

        var plan = new CascadePlan(request) { Boundary = DateTimeOffset.FromUnixTimeMilliseconds(
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()).UtcDateTime };
        var graph = new CascadeGraph(plan, items, lamps, sensors);
        var history = new CascadeHistory(db);
        if (!request.Restore) graph.Deactivate();
        else if (await history.LoadAsync(plan, items[request.Root]) is { } source)
        {
            graph.Restore(source);
            if (await db.CheckOpeningsAsync(plan.Boundary, plan.Sensors.Select(s => (s.Sensor,s.Lamp))) is { } conflict)
                plan.Block(conflict);
            await ResolveSettingsAsync(plan, items);
        }
        await history.CheckAsync(plan);
        await CheckFactsAsync(plan);
        plan.Blockers.Sort(StringComparer.Ordinal);
        plan.Stamp = AdminGuard.Sign(plan);
        return plan;
    }

    private async Task ResolveSettingsAsync(CascadePlan plan, Dictionary<Target, Item> items)
    {
        if (plan.Lamps.Count == 0) return;
        var defaults = await db.LightingProfiles.Where(p => p.IsActive && p.IsDefault)
            .Select(p => p.ProfileId).ToListAsync();
        var versions = await db.LightingProfileVersions
            .Where(v => v.Profile.IsActive && v.CreatedAt <= plan.Boundary)
            .OrderByDescending(v => v.VersionNumber)
            .Select(v => new { v.ProfileId, v.ProfileVersionId }).ToListAsync();
        foreach (var l in plan.Lamps)
        {
            var power = items.GetValueOrDefault(new("Luminaire", l.Lamp))?.Power;
            var group = l.Group is int g ? items.GetValueOrDefault(new("Group", g)) : null;
            int? profile = l.Individual ?? group?.ProfileId ?? (defaults.Count == 1 ? defaults[0] : null);
            var version = versions.FirstOrDefault(v => v.ProfileId == profile);
            if (power is not > 0 || version == null)
                plan.Block($"Світильник №{l.Lamp}: немає чинної версії профілю або паспортної потужності.");
            else
                plan.Settings.Add(new(l.Id, version.ProfileId, version.ProfileVersionId, power.Value));
        }
    }

    private async Task CheckFactsAsync(CascadePlan p)
    {
        var t = p.Boundary;
        var lampIds = p.Tree.Where(b => b.Item.Key.Kind == "Luminaire").Select(b => b.Item.Key.Id)
            .Concat(p.Sensors.Select(s => s.Lamp)).Distinct().ToArray();
        int? controller = p.Request.Root.Kind == "Controller" ? p.Request.Root.Id : null;
        var conflicts = await db.LightingCommands.Blocking(lampIds, controller)
            .OrderBy(c => c.CommandId).Select(c => new { c.CommandId, c.LuminaireId,
                c.ExecutionStatus, c.ManualModeStatus }).ToListAsync();
        foreach (var c in conflicts)
            p.Block($"Світильник №{c.LuminaireId}, команда №{c.CommandId}: " +
                (c.ExecutionStatus == "Pending" ? "очікує виконання. " : "") +
                (c.ManualModeStatus == "Active" ? "Активний ручний режим." : ""));

        if (p.Request.Restore) return;
        var la = p.Lamps.Select(l => l.Id).ToArray();
        var sa = p.Sensors.Select(s => s.Id).ToArray();
        // Для пізніх повідомлень важливий час події, а не ReceivedAt.
        if (la.Length > 0)
        {
            foreach (var id in await db.LuminaireStateHistories.Outside(la, t)
                .Select(s => s.AssignmentId).Distinct().ToListAsync())
                p.Block($"Конфігурація №{id}: стан на межі закриття або пізніше.");
            foreach (var id in await db.EnergyConsumptions.Outside(la, t)
                .Select(e => e.AssignmentId).Distinct().ToListAsync())
                p.Block($"Конфігурація №{id}: інтервал енергії ще не завершено.");
            foreach (var id in await db.LightingCommands.Outside(la, t).Select(c => c.CommandId).ToListAsync())
                p.Block($"Команда №{id}: час створення поза періодом.");
            foreach (var id in await db.CommandAcknowledgements.Outside(la, t)
                .Select(a => a.AcknowledgementId).ToListAsync())
                p.Block($"Підтвердження №{id}: час події або виконання поза періодом.");
        }
        if (sa.Length > 0 || la.Length > 0)
        {
            foreach (var id in await db.Telemetries.Outside(db.LuminaireAssignments, la, sa, t)
                .Select(x => x.SensorAssignmentId).Distinct().ToListAsync())
                p.Block($"Прив’язка датчика №{id}: вимірювання на межі закриття або пізніше.");
        }
    }

    public async Task<long> ConfirmAsync(CascadeRequest request, string stamp, string reason,
        bool confirmed, ClaimsPrincipal user)
    {
        if (user.Identity?.IsAuthenticated != true || !user.IsInRole("Administrator") ||
            !Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var author))
            throw new UnauthorizedAccessException();
        if (!confirmed || string.IsNullOrWhiteSpace(reason) || reason.Length > 1000 || !request.Valid)
            throw new ArgumentException("Вкажіть причину й підтвердьте дію.");

        try
        {
            return await WriteAsync(request, stamp, reason.Trim(), user, author);
        }
        catch (Exception ex) when (SensorChannels.IsConflict(ex) || ex.GetBaseException() is SqlException { Number: 51234 })
        {
            throw new CascadeConflictException();
        }
    }

    private async Task<long> WriteAsync(CascadeRequest request, string stamp, string reason,
        ClaimsPrincipal user, Guid author)
    {
        await using var tx = db.Database.CurrentTransaction == null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable) : null;
        if (tx == null && db.Database.CurrentTransaction!.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
            throw new CascadeConflictException();
        await db.EnterAsync();
        await AdminGuard.Check(db, user, true);
        // Спочатку отримуємо блокування читання. Повторний прохід після очікувань
        // фіксує спільну межу та перевіряє часові умови на момент запису.
        var plan = await PreviewAsync(request);
        if (plan.Stamp != stamp || plan.Blockers.Count != 0) throw new CascadeConflictException();
        await db.LockLampsAsync(plan.Lamps.Select(l => l.Lamp)
            .Concat(plan.Sensors.Select(s => s.Lamp))
            .Concat(plan.Tree.Where(n => n.Item.Key.Kind == "Luminaire").Select(n => n.Item.Key.Id)));
        plan = await PreviewAsync(request);
        if (plan.Stamp != stamp || plan.Blockers.Count != 0) throw new CascadeConflictException();

        var changes = plan.Tree.Where(n => n.Change).Select(n => new Transition(n.Item,
            CascadeHistory.Change(n.Item, request.Restore, plan.Boundary))).ToArray();
        if (changes.Length == 0) throw new CascadeConflictException();
        var writer = new CascadeWriter(db, plan);
        if (!request.Restore) await writer.CloseAsync();
        await writer.SetActivityAsync(changes);
        if (request.Restore) await writer.CreateAsync(author);

        var payload = new CascadeEvent(1, request.Root, plan.Boundary, request.SourceId, changes,
            plan.Lamps.ToArray(), plan.Sensors.ToArray(), writer.LampMap, writer.SensorMap, plan.Settings.ToArray());
        var row = audit.AddForPrincipal(user,
            request.Restore ? CascadeHistory.Restoration : CascadeHistory.Deactivation,
            request.Root.Kind, request.Root.Id.ToString(), payload.BeforeSnapshot(), payload, reason);
        row.CreatedAt = plan.Boundary;
        await db.SaveChangesAsync();
        if (tx != null) await tx.CommitAsync();
        return row.AuditId;
    }
}

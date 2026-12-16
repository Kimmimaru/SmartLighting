using System.Collections.Concurrent;
using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Application.Lighting;
using SmartLighting.Domain.Entities;
using SmartLighting.Infrastructure.Data;
using SmartLighting.Infrastructure.Identity;
using Unit = SmartLighting.Domain.Entities.Controller;

namespace SmartLighting.Infrastructure.Lighting;

public sealed class DeskError(string message) : Exception(message);
public record Sample(Memory Memory, decimal Lux, DateTime At, decimal Actual, bool Dark,
    string Mode, bool Fault, bool Invalid, decimal Auto, DateTime Saved, string? AmbiguousChannels = null);
public sealed class LiveCache
{
    public ConcurrentDictionary<long, Sample> States { get; } = new();
    public ConcurrentDictionary<int, DateTime> Seen { get; } = new();
    internal DateTime StartedAt { get; } = LiveService.Now;
}

public sealed partial class LiveService(SmartLightingDbContext db, DomainAuditService audit, LiveCache cache)
{
    public static DateTime Now => DateTime.UtcNow.TrimMilliseconds();
    public async Task<bool> IsTest()
    {
        var name = await db.Database.SqlQueryRaw<string>("SELECT CASE WHEN CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')) = HOST_NAME() AND SERVERPROPERTY('InstanceName') IS NULL THEN DB_NAME() ELSE N'' END AS [Value]").SingleAsync();
        return string.Equals(name, "SmartLightingDb_Test", StringComparison.OrdinalIgnoreCase);
    }
    public async Task RequireTest()
    {
        if (!await IsTest()) throw new DeskError("Для запуску стенда відкрийте SmartLightingDb_Test.");
    }

    private static Profile Settings(LightingProfileVersion p) => new(p.LuxOnThreshold,
        p.LuxOffThreshold, p.ThresholdHoldSeconds, p.DayBrightness, p.BaseBrightness,
        p.MotionBrightness, p.MotionHoldSeconds, p.FallbackNightStart, p.FallbackNightEnd,
        p.FallbackDayBrightness, p.FallbackNightBrightness, p.TelemetryStaleSeconds);

    private IQueryable<LuminaireAssignment> Current(DateTime t) =>
        db.LuminaireAssignments.Where(a => a.ValidFrom <= t && (a.ValidTo == null || a.ValidTo > t)
            && a.Luminaire.Device.IsActive == true && a.Luminaire.Device.IsSimulated
            && a.Controller.Device.IsActive == true && a.Controller.Device.IsSimulated
            && a.Zone.IsActive && a.Zone.City.IsActive && (a.Zone.Street == null || a.Zone.Street.IsActive)
            && (a.LightingGroup == null || a.LightingGroup.IsActive));

    public IQueryable<long> CurrentAssignmentIds(DateTime now) => Current(now).Select(a => a.AssignmentId);

    public async Task<string?> Provision(int id, bool revoke, ClaimsPrincipal user)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await RequireTest();
        var unit = await db.Controllers.SingleOrDefaultAsync(c => c.DeviceId == id && c.Device.IsSimulated
            && c.Device.IsActive == true) ?? throw new DeskError("Контролер недоступний.");
        string? key = null;
        if (revoke) unit.CredentialRevokedAt ??= Now;
        else
        {
            key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            unit.CredentialHash = "sim1." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
            unit.CredentialRevokedAt = null;
        }
        unit.LastSeenAt = null;
        audit.AddForPrincipal(user, revoke ? "SimulatorRevoked" : "SimulatorKeyIssued", "Controller", id.ToString());
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        cache.Seen.TryRemove(id, out _);
        return key;
    }

    // Кадр і перевірка прострочення одного контролера мають спільну точку серіалізації.
    private IQueryable<Unit> LockController(int id) =>
        db.Controllers.FromSql($"SELECT * FROM dbo.Controllers WITH (UPDLOCK,HOLDLOCK) WHERE DeviceId={id}");

    private async Task<Unit> Authenticate(int id, string key, bool writing = false)
    {
        await RequireTest();
        var source = writing ? LockController(id) : db.Controllers;
        var unit = await source.SingleOrDefaultAsync(c => c.DeviceId == id && c.Device.IsSimulated
            && c.Device.IsActive == true && c.CredentialRevokedAt == null);
        if (unit?.CredentialHash == null || key.Length != 64 ||
            !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(unit.CredentialHash),
            Encoding.ASCII.GetBytes("sim1." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))))))
            throw new UnauthorizedAccessException();
        return unit;
    }

    public async Task<LampInfo[]> Configuration(int id, string key)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var unit = await Authenticate(id, key);
        var now = Now;
        var rows = await Current(now).Where(a => a.ControllerId == id).AsNoTracking()
            // На вигинах алей довгота змінює напрям. У сцені зберігаємо нумерацію ряду.
            .OrderBy(a => a.ZoneId).ThenBy(a => a.GroupId).ThenBy(a => a.Luminaire.Device.DeviceCode)
            .Select(a => new { a.LuminaireId, a.AssignmentId, a.Luminaire.Device.DeviceCode,
                Zone = a.Zone.Name, Group = a.LightingGroup == null ? null : a.LightingGroup.Name,
                P = a.EffectiveProfileVersion, a.Luminaire.LastCommandVersion,
                Applied = a.LuminaireStateHistories.Where(s => s.IsCurrentEligible)
                    .OrderByDescending(s => s.DeviceMessage.OccurredAt)
                    .Select(s => s.ReportedCommandVersion).FirstOrDefault() }).ToListAsync();
        var ids = rows.Select(x => x.AssignmentId).ToArray();
        var manual = await db.LightingCommands.AsNoTracking()
            .Where(c => ids.Contains(c.AssignmentId) && c.ManualModeStatus == "Active")
            .ToDictionaryAsync(c => c.AssignmentId);
        await tx.CommitAsync();
        return rows.Select(x =>
        {
            cache.States.TryGetValue(x.AssignmentId, out var previous);
            var online = unit.LastSeenAt > now.AddSeconds(-60);
            var resume = online && manual.TryGetValue(x.AssignmentId, out var c) &&
                CanResume(c, x.AssignmentId, x.LastCommandVersion, now)
                ? ToOrder(c, true, unit.LastSeenAt!.Value.AddSeconds(60)) : null;
            return new LampInfo(x.LuminaireId, x.AssignmentId, x.DeviceCode, x.Zone, x.Group,
                Settings(x.P), resume, online ? previous?.Memory : null, x.Applied ?? 0);
        }).ToArray();
    }

    internal static bool CanResume(LightingCommand c, long assignment, long version, DateTime now) =>
        c.AssignmentId == assignment && c.CommandVersion == version && c.TargetMode == "Manual" &&
        c.ManualModeStatus == "Active" && c.ExecutionStatus == "Confirmed" && c.ValidUntil > now;

    private static Order ToOrder(LightingCommand c, bool resuming, DateTime? receiveBefore) =>
        new(c.LuminaireId, c.AssignmentId, c.CommandId, c.CommandVersion, c.TargetBrightness,
            c.TargetMode, DateTime.SpecifyKind(c.ValidUntil, DateTimeKind.Utc), resuming,
            receiveBefore is DateTime limit ? DateTime.SpecifyKind(limit, DateTimeKind.Utc) : null);

    private static void Finish(LightingCommand cmd, DateTime now, string manual, string pending)
    {
        if (cmd.ManualModeStatus == "Active")
        {
            cmd.ManualModeStatus = manual;
            cmd.ManualEndedAt = now;
        }
        if (cmd.ExecutionStatus == "Pending")
        {
            cmd.ExecutionStatus = pending;
            cmd.CompletedAt = now;
        }
    }

    private static LightingCommand NewCommand(ControlOperation op, LuminaireAssignment a, DateTime t,
        string mode, decimal level, string reason)
    {
        return new LightingCommand {
            Operation = op, LuminaireId = a.LuminaireId, AssignmentId = a.AssignmentId,
            ProfileVersionId = a.EffectiveProfileVersionId, CommandVersion = ++a.Luminaire.LastCommandVersion,
            TargetMode = mode, TargetBrightness = level, TransitionReason = reason,
            ExecutionStatus = "Pending", ManualModeStatus = mode == "Manual" ? "Active" : null,
            CreatedAt = t, ValidUntil = op.ExpiresAt ?? t.AddSeconds(15)
        };
    }

    public async Task<long> Manual(int lamp, long assignment, int? group, bool cancel, int level,
        int minutes, string reason, ClaimsPrincipal user, string? expected = null)
    {
        if (!user.IsInRole("Dispatcher") || !Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier),out var author))
            throw new UnauthorizedAccessException();
        if ((!cancel && (level is < 0 or > 100 || minutes is < 1 or > 1440)) ||
            string.IsNullOrWhiteSpace(reason) || reason.Length > 200)
            throw new DeskError("Перевірте причину, яскравість і тривалість.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await RequireTest();
        var t = Now;
        var rows = await Current(t).Where(a => group == null ? a.LuminaireId == lamp : a.GroupId == group)
            .OrderBy(a => a.LuminaireId).Include(a => a.Luminaire).Include(a => a.Controller).Include(a => a.EffectiveProfileVersion).ToListAsync();
        if (!rows.Any(a => a.LuminaireId == lamp && a.AssignmentId == assignment))
            throw new DeskError("Прив’язка змінилася. Виберіть світильник ще раз.");
        var ids = rows.Select(a => a.LuminaireId).ToArray();
        var previous = await db.LightingCommands.Where(c => ids.Contains(c.LuminaireId)
            && (c.ManualModeStatus == "Active" || c.ExecutionStatus == "Pending")).ToListAsync();
        if (cancel)
        {
            // Перевіряємо ВСЮ ціль до звуження списку і першого запису.
            // Поки чекали на блокування, міг сплинути строк ручного режиму.
            t = Now;
            var manual = previous.Where(c => c.ManualModeStatus == "Active")
                .ToDictionary(c => c.AssignmentId);
            var targets = rows.Select(a => {
                var c = manual.GetValueOrDefault(a.AssignmentId);
                return ManualTarget.At(a.LuminaireId,a.AssignmentId,c?.ManualModeStatus,
                    c?.ValidUntil,c?.CommandId,c?.CommandVersion,t);
            }).ToArray();
            if (string.IsNullOrEmpty(expected) || expected != ManualTarget.Stamp(group,targets))
                throw new DeskError("Ручна команда, прив’язка або склад групи змінилися. Оновіть карту й перевірте стан перед скасуванням.");
            var active = targets.Where(x => x.Command.HasValue).Select(x => x.Assignment).ToHashSet();
            rows = rows.Where(a => active.Contains(a.AssignmentId)).ToList();
            if (rows.Count == 0) throw new DeskError("Чинного ручного режиму немає. Оновіть карту.");
        }
        var op = new ControlOperation { InitiatedByUserId = author, TargetGroupId = group,
            TargetLuminaireId = group == null ? lamp : null, OperationType = cancel ? "CancelManual" : "SetManual",
            CreatedAt = t, ExpiresAt = cancel ? null : t.AddMinutes(minutes),
            RequestedBrightness = cancel ? null : level, Reason = reason.Trim() };
        var commands = new List<LightingCommand>();
        foreach (var a in rows)
        {
            cache.States.TryGetValue(a.AssignmentId, out var s);
            bool online = s != null && (t - s.At).TotalSeconds <= Math.Min(60,a.EffectiveProfileVersion.TelemetryStaleSeconds) && !s.Invalid && !s.Fault &&
                a.Controller.CredentialRevokedAt == null && a.Controller.LastSeenAt > t.AddSeconds(-60);
            if (!online && group == null && !cancel)
                throw new DeskError("Потрібен підключений справний світильник із чинними даними.");
            foreach (var old in previous.Where(c => c.LuminaireId == a.LuminaireId))
                Finish(old, t, cancel ? "Cancelled" : "Superseded", cancel ? "Cancelled" : "Superseded");
            var cmd = NewCommand(op,a,t,cancel ? "Automatic" : "Manual",
                cancel ? s?.Auto ?? 0m : level, cancel ? "ManualCancelled" : "Dispatcher");
            if (!online)
            {
                Finish(cmd,t,"Cancelled","Cancelled");
                cmd.ErrorMessage = "Не надіслано. Немає зв’язку або справних даних.";
            }
            commands.Add(cmd);
        }
        // Звільняємо UX_Commands_ActiveManual до INSERT. Усі кроки в одній транзакції.
        await db.SaveChangesAsync();
        db.LightingCommands.AddRange(commands);
        await db.SaveChangesAsync();
        audit.AddForPrincipal(user, op.OperationType, "ControlOperation", op.OperationId.ToString(),
            newValues: new { op.RequestedBrightness, op.ExpiresAt, Lamps = commands.Select(c=>c.LuminaireId) },
            reason: op.Reason);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return op.OperationId;
    }
}

internal static class SqlClock
{
    public static DateTime TrimMilliseconds(this DateTime value) =>
        new(value.Ticks - value.Ticks % TimeSpan.TicksPerMillisecond, value.Kind);
}

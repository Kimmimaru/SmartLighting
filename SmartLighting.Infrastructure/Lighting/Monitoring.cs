using System.Data;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Domain.Entities;

namespace SmartLighting.Infrastructure.Lighting;

public sealed partial class LiveService
{
    private const string MonitoringStarted = "SimulatorMonitoringStarted";

    // LastSeenAt скидається при зміні ключа. Прийнятий Heartbeat і LastSeenAt
    // записуються однією транзакцією з однаковим ReceivedAt.
    private IQueryable<int> Monitored()
    {
        var recent = cache.StartedAt.AddSeconds(-60);
        return db.Controllers.Where(c => c.Device.IsSimulated && c.Device.IsActive == true &&
            c.CredentialHash != null && c.CredentialRevokedAt == null && c.LastSeenAt != null &&
            c.DeviceMessages.Any(m => m.SourceDeviceId == c.DeviceId && m.MessageType == "Heartbeat" &&
                m.ProcessingStatus == "Accepted" && m.ReceivedAt == c.LastSeenAt) &&
            (c.LastSeenAt >= recent || c.AuditLogs.Any(a => a.Action == MonitoringStarted &&
                a.Result == "Success" && a.CreatedAt <= c.LastSeenAt)))
            .Select(c => c.DeviceId);
    }

    // Строки обробляємо незалежно від наявності кадру у пам’яті поточного Web.
    private IQueryable<LightingCommand> Outstanding() =>
        db.LightingCommands.Where(c => (c.ManualModeStatus == "Active" || c.ExecutionStatus == "Pending") &&
            c.LuminaireAssignment.Controller.Device.IsSimulated && c.LuminaireAssignment.Luminaire.Device.IsSimulated);

    public async Task Sweep()
    {
        await RequireTest();
        var now = Now;
        var monitored = Monitored();
        var expired = Outstanding().Where(c => c.ValidUntil <= now ||
            (c.ExecutionStatus == "Pending" && c.SentAt <= now.AddSeconds(-5)))
            .Select(c => c.LuminaireAssignment.ControllerId);
        var lost = db.Controllers.Where(c => c.LastSeenAt <= now.AddSeconds(-60) &&
                monitored.Contains(c.DeviceId) && !db.Incidents.Any(i => i.DeviceId == c.DeviceId &&
                    i.CauseKey == "Sim/ConnectionLost" && i.ResolvedAt == null))
            .Select(c => c.DeviceId);
        var ids = await lost.Union(expired).ToListAsync();
        foreach (var id in ids)
        {
            // Кандидати могли змінитися під час очікування блокування.
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var controller = await LockController(id).AsNoTracking().SingleOrDefaultAsync();
            if (controller == null) continue;
            var t = Now;
            bool watching = await monitored.ContainsAsync(id);
            bool offline = watching && controller.LastSeenAt <= t.AddSeconds(-60);
            await CheckDeadlines(id,t,watching,offline);
            await tx.CommitAsync();
            db.ChangeTracker.Clear();
        }
    }

    private static bool FinishDue(LightingCommand c, DateTime t)
    {
        // Вичерпаний строк дії не стирає вже пропущений строк очікування ACK.
        bool timeout = c.ExecutionStatus == "Pending" && c.SentAt <= t.AddSeconds(-5);
        Finish(c,t,c.ValidUntil <= t ? "Ended" : "Cancelled",timeout ? "Timeout" : "Cancelled");
        return timeout;
    }

    // Виконується під блокуванням контролера. Кадр відновлення може
    // випередити перший такт MonitorWorker після тривалої зупинки.
    private async Task CheckDeadlines(int id, DateTime t, bool watching, bool offline)
    {
        var due = await Outstanding().Where(c => c.LuminaireAssignment.ControllerId == id &&
            (offline || c.ValidUntil <= t || (c.ExecutionStatus == "Pending" && c.SentAt <= t.AddSeconds(-5))))
            .ToListAsync();
        var affected = due.Select(c => c.LuminaireId).Append(id).Distinct().ToArray();
        var open = await db.Incidents.Where(i => affected.Contains(i.DeviceId) && i.ResolvedAt == null &&
            (i.CauseKey == "Sim/ConnectionLost" || i.CauseKey == "Sim/CommandTimeout")).ToListAsync();
        // Повтор перевірки після запуску не є новим сигналом від пристрою.
        if (offline && !open.Any(i => i.DeviceId == id && i.CauseKey == "Sim/ConnectionLost"))
            Notice(open,id,"ConnectionLost",true,null,t,"Понад 60 секунд без зв’язку з контролером.");
        await LoadReports(open);
        foreach (var c in due)
        {
            bool timeout = FinishDue(c,t);
            if (timeout && watching)
                Notice(open,c.LuminaireId,"CommandTimeout",true,null,t,"Команду не підтверджено вчасно.");
        }
        await db.SaveChangesAsync();
    }
}

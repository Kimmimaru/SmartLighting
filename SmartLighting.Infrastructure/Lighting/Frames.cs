using System.Data;
using SmartLighting.Application.Repairs;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Application.Lighting;
using SmartLighting.Infrastructure.Data;
using SmartLighting.Infrastructure.History;
using SmartLighting.Domain.Entities;

namespace SmartLighting.Infrastructure.Lighting;

public sealed partial class LiveService
{
    // Scoped to the current frame/sweep. No optional table query on unconfigured installations.
    private Dictionary<long, IncidentAssignment> reports = new();
    private async Task LoadReports(List<Incident> incidents)
    {
        reports.Clear();
        if (incidents.Count == 0 || !await db.HasTasks()) return;
        var ids = incidents.Select(i => i.IncidentId).ToArray();
        reports = await db.IncidentAssignments.Where(x => ids.Contains(x.IncidentId) &&
            x.ReportedAt != null && !db.IncidentAssignments.Any(y => y.IncidentId == x.IncidentId &&
                y.AssignmentId > x.AssignmentId)).ToDictionaryAsync(x => x.IncidentId);
    }

    // Один кадр стосується одного контролера. Усе, крім кешу, фіксується спільним commit.
    public async Task<Reply> Process(int id, string key, Frame frame)
    {
        if (frame.Uid == Guid.Empty || frame.Minute is < 0 or >= 1440 || frame.Lux is < 0 or > 100000
            || frame.At.Kind != DateTimeKind.Utc || frame.Lamps is not { Length: > 0 and <= 100 }
            || frame.Lamps.Any(x => x == null || x.Actual is < 0 or > 100 || x.Version < 0 ||
                x.Mode is not ("Manual" or "Automatic" or "Fallback")) ||
            frame.Lamps.Select(x=>x.Id).Distinct().Count() != frame.Lamps.Length)
            throw new DeskError("Некоректний пакет станів.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var unit = await Authenticate(id,key,writing:true);
        var t = Now;
        var at = frame.At.TrimMilliseconds();
        byte[] hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(frame));
        var repeat = await db.DeviceMessages.AsNoTracking().SingleOrDefaultAsync(m => m.MessageUid == frame.Uid);
        if (repeat != null)
        {
            if (repeat.ControllerId != id || !hash.SequenceEqual(repeat.PayloadHash))
                throw new DeskError("Конфлікт ідентифікатора повідомлення.");
            return new Reply([], true);
        }
        if (at > t.AddSeconds(2) || at < t.AddSeconds(-15) ||
            await db.DeviceMessages.AnyAsync(m => m.ControllerId == id && m.MessageType == "Heartbeat"
                && m.ProcessingStatus == "Accepted" && m.OccurredAt >= at))
            throw new DeskError("Перевірте час на стенді. Кадр застарів або вже замінений.");
        var ids = frame.Lamps.Select(x=>x.Id).ToArray();
        var rows = await Current(t).Where(a => a.ControllerId == id && ids.Contains(a.LuminaireId))
            .Include(a => a.Luminaire).Include(a => a.EffectiveProfileVersion)
            .ToDictionaryAsync(a => a.LuminaireId);
        var sensors = await db.SensorAssignments.Supported().AsNoTracking().Include(a=>a.Sensor).ThenInclude(s=>s.SensorType)
            .Where(s=>ids.Contains(s.LuminaireId) && s.ValidFrom <= at && (s.ValidTo == null || s.ValidTo > at)
                && s.Sensor.Device.IsActive == true && s.Sensor.Device.IsSimulated).ToListAsync();
        if (unit.LastSeenAt <= t.AddSeconds(-60) && await Monitored().ContainsAsync(id))
        {
            // Ще маємо час попереднього прийнятого кадру. Фіксуємо виявлену
            // прогалину зараз, а не заднім числом. Відхилений кадр відкочує все.
            await CheckDeadlines(id,t,watching:true,offline:true);
        }
        var ackIds = frame.Lamps.Where(l=>l.Ack.HasValue).Select(l=>l.Ack!.Value).ToArray();
        // Після втрати HTTP-відповіді новий кадр може повторити вже прийнятий ACK.
        var acknowledged = ackIds.Length == 0 ? new HashSet<long>() :
            await db.CommandAcknowledgements.Where(x => ackIds.Contains(x.CommandId))
                .Select(x => x.CommandId).ToHashSetAsync();
        var commands = await db.LightingCommands.Where(c=>ids.Contains(c.LuminaireId) &&
            (c.ExecutionStatus == "Pending" || c.ManualModeStatus == "Active" || ackIds.Contains(c.CommandId)))
            .OrderByDescending(c=>c.CommandVersion).ToListAsync();
        var incidents = await db.Incidents.Where(i=>i.ResolvedAt == null &&
            (ids.Contains(i.DeviceId) || i.DeviceId == id) && i.CauseKey.StartsWith("Sim/")).ToListAsync();
        await LoadReports(incidents);
        var changes = new Dictionary<long, Sample>();
        var outgoing = new List<LightingCommand>();
        var resume = new List<Order>();
        var waiting = new List<LuminaireStateHistory>();
        var scene = TimeOnly.MinValue.AddMinutes(frame.Minute);
        var beat = Message(id, "Heartbeat", frame.Uid);
        bool afterLoss = unit.LastSeenAt == null || unit.LastSeenAt <= t.AddSeconds(-60);
        // Один запис при першому прийнятому кадрі після видачі ключа.
        // Після перезапуску наявну реєстрацію не дублюємо. Весь кадр атомарний.
        if (unit.LastSeenAt == null || (!cache.Seen.ContainsKey(id) &&
            !await db.AuditLogs.AnyAsync(x => x.ControllerId == id && x.Action == MonitoringStarted &&
                x.Result == "Success" && x.CreatedAt <= unit.LastSeenAt)))
            db.AuditLogs.Add(new AuditLog {
                ActorType = "Controller", ControllerId = id, EntityType = "Controller",
                EntityId = id.ToString(), Action = MonitoringStarted, Result = "Success", CreatedAt = t
            });
        unit.LastSeenAt = t;
        Notice(incidents,id,"ConnectionLost",false,beat,t,"Зв’язок відновлено.");

        DeviceMessage Message(int source,string type,Guid? uid=null) => db.DeviceMessages.Add(new DeviceMessage {
            MessageUid = uid ?? Guid.NewGuid(), ControllerId = id, SourceDeviceId = source, MessageType = type,
            OccurredAt = at, ReceivedAt = t, ProcessingStatus = "Accepted", PayloadHash = hash
        }).Entity;

        foreach (var r in frame.Lamps.OrderBy(x=>x.Id))
        {
            if (!rows.TryGetValue(r.Id,out var a) || a.AssignmentId != r.Assignment ||
                a.ValidFrom > at || (a.ValidTo.HasValue && at >= a.ValidTo) || r.Version > a.Luminaire.LastCommandVersion)
                throw new DeskError("Конфігурація змінилася. Завантажте ділянку повторно.");
            var p = Settings(a.EffectiveProfileVersion);
            if ((t - at).TotalSeconds > p.Stale) throw new DeskError("Застарілий вимір.");
            var bindings = sensors.Where(x=>x.LuminaireId == r.Id).ToArray();
            var lux = bindings.Where(x => x.Sensor.SensorType.Code == "LUX").ToArray();
            var motion = bindings.Where(x => x.Sensor.SensorType.Code == "MOTION").ToArray();
            bool luxOk = !r.SensorFault && lux.Length == 1 && frame.Lux >= lux[0].Sensor.MinValue
                && frame.Lux <= lux[0].Sensor.MaxValue;
            bool motionOk = !r.SensorFault && motion.Length == 1 && motion[0].Sensor.MinValue <= 0
                && motion[0].Sensor.MaxValue >= 1;
            bool invalid = !luxOk || !motionOk;
            string? ambiguous = (lux.Length > 1, motion.Length > 1) switch
            {
                (true,true) => "LUX і MOTION",
                (true,false) => "LUX",
                (false,true) => "MOTION",
                _ => null
            };
            cache.States.TryGetValue(a.AssignmentId, out var old);
            if (old != null && old.At >= at) throw new DeskError("Кадр уже замінено новішим.");
            var auto = Adaptive.Evaluate(p,afterLoss ? new() : old?.Memory ?? new(),at,scene,frame.Lux,r.Motion,invalid);
            var own = commands.Where(c=>c.AssignmentId == r.Assignment).ToList();
            LightingCommand? ack = null;
            bool late = false;
            if (r.Ack.HasValue)
            {
                ack = own.FirstOrDefault(c=>c.CommandId == r.Ack && c.CommandVersion == r.Version);
                if (ack?.SentAt == null || at < ack.SentAt.Value.AddSeconds(-2))
                    throw new DeskError("Команда не належить цьому сеансу.");
                if (acknowledged.Contains(ack.CommandId)) ack = null;
                else late = ack.ExecutionStatus != "Pending" || ack.CommandVersion != a.Luminaire.LastCommandVersion ||
                    t > ack.SentAt.Value.AddSeconds(5) || t >= ack.ValidUntil;
            }
            bool save = old == null || ack != null || r.Motion || r.Actual != old.Actual || r.Mode != old.Mode ||
                r.Fault != old.Fault || old.Invalid != invalid || old.Lux != frame.Lux ||
                (at - old.Saved).TotalSeconds >= Math.Min(10,Math.Max(1,p.Stale/2)) || afterLoss;
            bool dark = auto.Memory.Night ?? p.NightAt(scene);
            var sample = new Sample(auto.Memory,frame.Lux,at,r.Actual,dark,r.Mode,r.Fault,invalid,
                auto.Brightness,save ? at : old!.Saved,ambiguous);
            if (save)
            {
                void Measure(SensorAssignment sensor, decimal value) =>
                    db.Telemetries.Add(new Telemetry { DeviceMessage = Message(sensor.SensorId,"Telemetry"),
                        MessageType = "Telemetry",SensorAssignmentId = sensor.SensorAssignmentId,Value = value });
                // Не приписуємо показ довільному датчику. За неоднозначності
                // один справний канал зберігаємо, автоматика лишається в резерві.
                if (!invalid || ambiguous != null)
                {
                    if (luxOk) Measure(lux[0],frame.Lux);
                    if (motionOk) Measure(motion[0],r.Motion ? 1m : 0m);
                }
                var msg = Message(r.Id, ack != null ? "Acknowledgement" : afterLoss ? "Sync" : "State");
                if (ack != null)
                {
                    bool done = !r.Fault && ack.TargetBrightness == r.Actual && ack.TargetMode == r.Mode;
                    db.CommandAcknowledgements.Add(new CommandAcknowledgement {
                        CommandId = ack.CommandId, DeviceMessage = msg, MessageType = msg.MessageType,
                        IsLate = late, Result = done ? "Executed" : "Failed", ExecutedAt = done ? at : null
                    });
                    if (!late)
                    {
                        ack.ExecutionStatus = done ? "Confirmed" : "Rejected";
                        ack.CompletedAt = t;
                        if (!done) Finish(ack,t,"Cancelled","Cancelled");
                        Notice(incidents,r.Id,"CommandRejected",!done,msg,t,"Команду не виконано.");
                        if (done) Notice(incidents,r.Id,"CommandTimeout",false,msg,t,"Виконання підтверджено.");
                    }
                }
                waiting.Add(new LuminaireStateHistory { DeviceMessage = msg, MessageType = msg.MessageType,
                    AssignmentId = a.AssignmentId, ProfileVersionId = a.EffectiveProfileVersionId,
                    CommandId = ack?.CommandId, ReportedCommandVersion = r.Version, ActualBrightness = r.Actual,
                    ControlMode = r.Mode, HealthStatus = r.Fault ? "Fault" : "Healthy",
                    DataQuality = late ? "Stale" : "Valid", IsCurrentEligible = !late });
                if (!late)
                {
                    Notice(incidents,r.Id,"DeviceFault",r.Fault,msg,t,"Відмова світильника.");
                    Notice(incidents,r.Id,"InvalidTelemetry",invalid,msg,t, ambiguous == null
                        ? "Перевірте датчики руху та освітленості."
                        : $"Неоднозначні прив’язки {ambiguous}. Перевірте датчики світильника.");
                    if (old != null && at > old.Saved && (at-old.Saved).TotalSeconds <= p.Stale && !afterLoss)
                    {
                        var elapsed = at - old.Saved;
                        db.EnergyConsumptions.Add(new EnergyConsumption {
                            AssignmentId = a.AssignmentId, IntervalStart = old.Saved, IntervalEnd = at,
                            EnergyKwh = Adaptive.Energy(a.RatedPowerAtAssignmentW,old.Actual,elapsed),
                            BaselineEnergyKwh = old.Dark ? Adaptive.Energy(a.RatedPowerAtAssignmentW,100,elapsed) : null,
                            Source = "Calculated", DataQuality = "Complete", IsComparable = old.Dark, UpdatedAt = t
                        });
                    }
                }
            }
            if (late) continue;
            changes[a.AssignmentId] = sample;
            foreach (var c in own)
            {
                if (c.ValidUntil <= t || invalid || afterLoss || r.Fault ||
                    (c.ExecutionStatus == "Pending" && c.SentAt <= t.AddSeconds(-5)))
                {
                    if (FinishDue(c,t) && !afterLoss)
                        Notice(incidents,r.Id,"CommandTimeout",true,beat,t,"За 5 секунд не надійшло підтвердження.");
                }
            }
            if (r.Fault) continue;
            var pending = own.FirstOrDefault(c=>c.ExecutionStatus == "Pending");
            var manual = own.FirstOrDefault(c=>c.ManualModeStatus == "Active");
            if (manual != null && CanResume(manual, a.AssignmentId, a.Luminaire.LastCommandVersion, t)
                && (r.Version != manual.CommandVersion || r.Mode != manual.TargetMode || r.Actual != manual.TargetBrightness))
                resume.Add(ToOrder(manual, true, t.AddSeconds(60)));
            if (pending != null && pending.TargetMode != "Manual" &&
                (pending.TargetMode != auto.Mode || pending.TargetBrightness != auto.Brightness))
            {
                Finish(pending,t,"Superseded","Superseded");
                pending = null;
            }
            if (pending == null && manual == null && (r.Actual != auto.Brightness || r.Mode != auto.Mode))
            {
                var op = new ControlOperation { TargetLuminaireId = r.Id, OperationType = "ApplyAuto",
                    CreatedAt = t, Reason = auto.Reason };
                pending = NewCommand(op,a,t,auto.Mode,auto.Brightness,auto.Reason);
                db.LightingCommands.Add(pending);
            }
            if (pending != null)
            {
                pending.SentAt ??= t;
                outgoing.Add(pending);
            }
        }
        if (!cache.Seen.ContainsKey(id) ||
            rows.Values.Any(a => !cache.States.ContainsKey(a.AssignmentId)))
            await db.ObserveScene(t,rows.Values,sensors);
        // TR_States_Consistency перевіряє, чи вже існує відповідний ACK.
        await db.SaveChangesAsync();
        db.LuminaireStateHistories.AddRange(waiting);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        foreach (var pair in changes) cache.States[pair.Key] = pair.Value;
        cache.Seen[id] = t;
        return new(outgoing.Select(c=>ToOrder(c, false, c.SentAt?.AddSeconds(5))).Concat(resume).ToArray());
    }

    private void Notice(List<Incident> items,int device,string kind,bool bad,DeviceMessage? message,DateTime t,string text)
    {
        var item = items.FirstOrDefault(x=>x.DeviceId == device && x.CauseKey == "Sim/"+kind && x.ResolvedAt == null);
        if (bad && item == null)
        {
            item = new Incident { DeviceId = device, IncidentType = kind, CauseKey = "Sim/"+kind,
                Severity = kind == "DeviceFault" ? "Critical" : "Warning", Description = text,
                OpenedAt = t, LastDetectedAt = t, OccurrenceCount = 1, OpenedByMessage = message };
            db.Incidents.Add(item);
            items.Add(item);
        }
        else if (item != null)
            RepairRules.RecordSignal(item, reports.GetValueOrDefault(item.IncidentId), bad, message, t);
    }

}

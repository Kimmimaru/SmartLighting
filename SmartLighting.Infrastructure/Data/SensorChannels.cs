using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace SmartLighting.Infrastructure.Data;

public readonly record struct SensorPeriod(int Sensor, int Lamp, string Code, DateTime From, DateTime? To)
{
    public bool Overlaps(SensorPeriod other) =>
        (To == null || other.From < To) && (other.To == null || From < other.To);
}

public static class SensorChannels
{
    // Серіалізуємо лише адміністративні зміни прив’язок. Інакше два читачі
    // Serializable можуть одночасно утримувати діапазон порожнього індексу
    // до INSERT. Блокування живе до завершення транзакції, в усіх процесах Web.
    public static async Task EnterAsync(this SmartLightingDbContext db)
    {
        if (db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
            throw new InvalidOperationException("Потрібна транзакція Serializable для зміни прив’язок.");
        await db.Database.ExecuteSqlRawAsync("""
            DECLARE @rc int;
            EXEC @rc=sys.sp_getapplock @Resource=N'SmartLighting.SensorChannels',
                @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000;
            IF @rc<0 THROW 51235,N'Sensor channels busy',1;
            """);
    }

    public static async Task LockLampsAsync(this SmartLightingDbContext db, IEnumerable<int> lamps)
    {
        // Окремі запити гарантують порядок отримання блокувань незалежно від плану SQL.
        foreach (var id in lamps.Where(i => i > 0).Distinct().Order())
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT DeviceId FROM dbo.Luminaires WITH (UPDLOCK,HOLDLOCK) WHERE DeviceId={id}");
    }

    public static async Task LockSensorMoveAsync(this SmartLightingDbContext db, int sensor, int? target)
    {
        await db.EnterAsync();
        var source = await db.SensorAssignments.AsNoTracking()
            .Where(x => x.SensorId == sensor && x.ValidTo == null)
            .Select(x => x.LuminaireId).SingleOrDefaultAsync();
        await db.LockLampsAsync([source,target ?? 0]);
    }

    // Операції програми відкривають періоди на одній межі. Закриті тут
    // зв’язки не перетинаються з новими. Враховуємо і майбутні призначення.
    public static async Task<string?> CheckOpeningsAsync(this SmartLightingDbContext db, DateTime at,
        IEnumerable<(int Sensor,int Lamp)> openings, params long[] closing)
    {
        var adds = openings.ToArray();
        if (adds.Length == 0) return null;
        var sensors = adds.Select(x => x.Sensor).Distinct().ToArray();
        var lamps = adds.Select(x => x.Lamp).Distinct().ToArray();
        var codes = await db.Sensors.AsNoTracking().Where(s => sensors.Contains(s.DeviceId))
            .Select(s => new { s.DeviceId, s.SensorType.Code })
            .ToDictionaryAsync(s => s.DeviceId,s => s.Code);
        foreach (var id in sensors)
            if (!codes.TryGetValue(id,out var code) || !SensorCatalog.Supports(code))
                return $"Датчик №{id} ({code ?? "невідомий тип"}) недоступний. Часткове виконання заборонене.";

        var remaining = await db.SensorAssignments.AsNoTracking()
            .Where(a => (a.ValidTo == null || a.ValidTo > at) &&
                (lamps.Contains(a.LuminaireId) || sensors.Contains(a.SensorId)) &&
                !closing.Contains(a.SensorAssignmentId))
            .Select(a => new SensorPeriod(a.SensorId,a.LuminaireId,a.Sensor.SensorType.Code,a.ValidFrom,a.ValidTo))
            .ToListAsync();
        return Conflict(remaining,adds.Select(x => new SensorPeriod(x.Sensor,x.Lamp,codes[x.Sensor],at,null)));
    }

    // Перевіряємо всі додавання між собою й із залишком. Суто закриття
    // дозволене навіть на старій лампі з кількома однаковими датчиками.
    public static string? Conflict(IEnumerable<SensorPeriod> existing, IEnumerable<SensorPeriod> proposed)
    {
        var periods = existing.ToList();
        foreach (var next in proposed)
        {
            foreach (var row in periods)
            {
                if (!row.Overlaps(next)) continue;
                if (row.Sensor == next.Sensor)
                    return $"Датчик №{row.Sensor} уже має прив’язку в цьому періоді. Оновіть дані.";
                if (row.Lamp == next.Lamp && row.Code == next.Code)
                    return $"На світильнику №{row.Lamp} канал {row.Code} уже зайнятий датчиком №{row.Sensor}. " +
                           "Зміни не збережено. Перевірте прив’язки або скористайтеся заміною датчика.";
            }
            periods.Add(next);
        }
        return null;
    }

    public static bool IsConflict(Exception ex) =>
        ex.GetBaseException() is SqlException { Number: 1205 or 1222 or 51235 or 51103 or 51111 } ||
        ex.GetBaseException() is SqlException { Number: 2601 or 2627 } sql &&
            sql.Message.Contains("UX_SA_Current",StringComparison.Ordinal);
}

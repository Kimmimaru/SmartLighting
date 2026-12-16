using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Domain.Entities;
using SmartLighting.Infrastructure.Data;

namespace SmartLighting.Infrastructure.History;

public readonly record struct NameKey(string Type, string Id)
{
    public NameKey(string type, int id) : this(type, id.ToString()) { }
    public static NameKey Person(Guid id) => new("Employee", id.ToString());
}

// Відновлюємо тільки назви зі знімків, без контактних чи облікових даних.
// Час подій і меж періодів у БД завжди UTC.
public sealed class HistoryNames
{
    public const string Recorded = "HistoryNameRecorded";
    public const string Unknown = "назва на дату невідома";
    private record Change(DateTime At, long AuditId, string? Before, string? After);
    private readonly Dictionary<NameKey,Change[]> changes;

    public HistoryNames(IEnumerable<AuditLog> records)
    {
        changes = records.Where(x => x.Result == "Success" && x.EntityType != null && x.EntityId != null &&
                x.Action is Recorded or "Login" or "EmployeeCreated" or "EmployeeUpdated" or "DeviceCreated" or
                "DeviceUpdated" or "TerritoryCreated" or "TerritoryUpdated")
            .Where(x => x.Action != "Login" || x is { EntityType: "Employee", NewValues: not null })
            .GroupBy(x => new NameKey(x.EntityType!, x.EntityId!.ToLowerInvariant()))
            .ToDictionary(g => g.Key, g => g.OrderBy(x => x.CreatedAt).ThenBy(x => x.AuditId)
                .Select(x => new Change(x.CreatedAt, x.AuditId, Read(g.Key,x.PreviousValues),
                    Read(g.Key,x.NewValues))).ToArray());
    }

    private static string? Read(NameKey key, string? json)
    {
        if (json == null) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            string? Text(string field) => root.TryGetProperty(field,out var value) &&
                value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
                    ? value.GetString()!.Trim() : null;
            if (key.Type != "Employee") return Text("Name");
            if (Text("FullName") is string full) return full;
            return Text("FirstName") is string first && Text("LastName") is string last
                ? $"{first} {last}" : null;
        }
        catch (JsonException) { return null; }
    }

    public static async Task<HistoryNames> Load(SmartLightingDbContext db, IEnumerable<NameKey> keys)
    {
        var requested = keys.Distinct().ToArray();
        if (requested.Length == 0) return new([]);
        var ids = requested.Select(x => x.Id).Distinct().ToArray();
        var types = requested.Select(x => x.Type).Distinct().ToArray();
        var records = await db.AuditLogs.AsNoTracking().Where(x => x.Result == "Success" &&
            types.Contains(x.EntityType!) && ids.Contains(x.EntityId!) &&
            (x.Action == Recorded || (x.Action == "Login" && x.NewValues != null) || x.Action == "EmployeeCreated" || x.Action == "EmployeeUpdated" ||
             x.Action == "DeviceCreated" || x.Action == "DeviceUpdated" ||
             x.Action == "TerritoryCreated" || x.Action == "TerritoryUpdated")).ToListAsync();
        return new(records);
    }

    // Подія, що припала точно на межу двох різних назв, без порядкового
    // номера аудиту не визначає порядку операцій у межах мілісекунди.
    public string? At(NameKey key, DateTime time, long? auditId = null)
    {
        if (!changes.TryGetValue(key,out var all)) return null;
        if (auditId == null && all.Any(x => x.At == time && x.Before != null && x.Before != x.After))
            return null;
        int pos = Array.FindLastIndex(all,x => x.At < time ||
            x.At == time && (auditId == null || x.AuditId <= auditId));
        if (pos < 0 || all[pos].After == null) return null;
        var current = all[pos].After;
        if (pos+1 < all.Length && all[pos+1].Before is string before && before != current)
            return null;
        return current;
    }

    public string Range(NameKey key, DateTime first, DateTime last)
    {
        var start = At(key,first);
        if (first == last || !changes.TryGetValue(key,out var all)) return start ?? Unknown;
        // При повторному перейменуванні А → Б → А останню назву потрібно зберегти.
        // Остання межа теж може припасти на неоднозначну мілісекунду.
        var known = new List<string>();
        bool partial = false;
        void Include(string? value)
        {
            if (value == null) partial = true;
            else if (known.LastOrDefault() != value) known.Add(value);
        }
        Include(start);
        foreach (var c in all.Where(c => c.At > first && c.At < last))
            Include(At(key,c.At,c.AuditId));
        Include(At(key,last));
        if (known.Count == 0) return Unknown;
        return string.Join(" → ",known) + (partial ? " (частина періоду без назви)" : "");
    }

    public string Employee(Guid? id, DateTime when, long? auditId = null) =>
        id.HasValue ? At(NameKey.Person(id.Value),when,auditId) ?? "Ім’я на дату невідоме" : "Не зазначено";

    // Для імпортованих довідників без журналу єдиний достовірний початок
    // історії назви — перше спостереження. Не поширюємо його на минулі дати.
    public static async Task Observe(SmartLightingDbContext db, DateTime at, Dictionary<NameKey,string> values)
    {
        var history = await Load(db,values.Keys);
        foreach (var (key,name) in values)
        {
            if (string.IsNullOrWhiteSpace(name) || history.changes.TryGetValue(key,out var all) && all[^1].After == name) continue;
            db.AuditLogs.Add(new AuditLog {
                ActorType = "System", Action = Recorded, Result = "Success", CreatedAt = at,
                EntityType = key.Type, EntityId = key.Id,
                NewValues = key.Type == "Employee" ? JsonSerializer.Serialize(new { FullName = name })
                    : JsonSerializer.Serialize(new { Name = name })
            });
        }
    }
}

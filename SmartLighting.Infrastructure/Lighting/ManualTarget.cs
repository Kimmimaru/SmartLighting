using System.Security.Cryptography;
using System.Text.Json;

namespace SmartLighting.Infrastructure.Lighting;

// Стан для звірки діалогу. Телеметрія, автоматичні команди й сам ACK
// не змінюють об’єкт, ручний режим якого збирається скасувати диспетчер.
public readonly record struct ManualTarget(int Lamp, long Assignment, long? Command, long? Version)
{
    public static ManualTarget At(int lamp, long assignment, string? status, DateTime? until,
        long? command, long? version, DateTime now) =>
        status == "Active" && until > now
            ? new(lamp,assignment,command,version)
            : new(lamp,assignment,null,null);

    public static string Stamp(int? group, IEnumerable<ManualTarget> targets)
    {
        // Включаємо також членів групи без ручного режиму. Зміна складу
        // має зробити підтвердження нечинним навіть за однакової кількості ламп.
        var state = new { Group = group, Lamps = targets.OrderBy(x => x.Lamp).ThenBy(x => x.Assignment) };
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(state)));
    }
}

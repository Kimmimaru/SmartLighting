namespace SmartLighting.Application.Lighting;

// Час сцени задає освітленість і резервний розклад. Інтервали вимірюємо окремо.
public sealed record Profile(decimal On, decimal Off, int Hold, decimal Day, decimal Base,
    decimal Motion, int AfterMotion, TimeOnly Start, TimeOnly End, decimal SafeDay,
    decimal SafeNight, int Stale)
{
    public static Profile Demo => new(30, 50, 10, 0, 30, 100, 60, new(18,0), new(6,0), 0, 100, 30);
    public bool NightAt(TimeOnly t) => Start < End ? t >= Start && t < End : t >= Start || t < End;
    public decimal Backup(TimeOnly t) => NightAt(t) ? SafeNight : SafeDay;
}

public record Memory(bool? Night = null, DateTime? Since = null, DateTime? LastMotion = null,
    DateTime? Seen = null, bool? Candidate = null);
public record Decision(Memory Memory, decimal Brightness, string Mode, string Reason);

public static class Adaptive
{
    public static Decision Evaluate(Profile p, Memory m, DateTime now, TimeOnly scene,
        decimal lux, bool motion, bool unavailable, decimal? manual = null)
    {
        if (unavailable)
            return new(new Memory(), p.Backup(scene), "Fallback", "LocalSchedule");
        if (m.Seen.HasValue && (now < m.Seen || now - m.Seen > TimeSpan.FromSeconds(p.Stale)))
            m = new();
        bool? candidate = lux < p.On ? true : lux > p.Off ? false : null;
        bool? night = m.Night;
        DateTime? since = candidate == null || candidate == night ? null :
            candidate == m.Candidate ? m.Since ?? now : now;
        if (since.HasValue && (now - since.Value).TotalSeconds >= p.Hold)
        {
            night = candidate;
            since = null;
        }
        bool dark = night ?? p.NightAt(scene);
        DateTime? last = !dark ? null : motion ? now : m.LastMotion;
        bool boosted = last.HasValue && (now - last.Value).TotalSeconds < p.AfterMotion;
        var next = new Memory(night, since, last, now, candidate);
        if (manual.HasValue) return new(next, manual.Value, "Manual", "Dispatcher");
        return new(next, !dark ? p.Day : boosted ? p.Motion : p.Base, "Automatic",
            !dark ? "Day" : boosted ? "Motion" : "NightBase");
    }

    public static decimal LuxAt(double hour) =>
        (decimal)Math.Round(Math.Clamp(40 + 115 * Math.Sin((hour - 6) * Math.PI / 12), 3, 155), 1);

    public static decimal Energy(decimal watts, decimal percent, TimeSpan length)
        => watts * percent * length.Ticks / TimeSpan.TicksPerHour / 100000m;

    public static bool Crossed(double from, double to, double x, double radius)
        => Math.Min(from, to) <= x + radius && Math.Max(from, to) >= x - radius;
}

public record LampInfo(int Id, long Assignment, string Code, string Zone, string? Group, Profile Profile,
    Order? Resume = null, Memory? Previous = null, long AppliedVersion = 0)
{
    // Спочатку встановлюємо стан моделі, лише потім надсилаємо перший вимір.
    public (Decision State, long Version, DateTime Until) Start(DateTime now, TimeOnly scene, decimal lux)
    {
        var manual = Resume is { Resuming: true, Mode: "Manual" } c &&
            c.AppliesTo(this, AppliedVersion, now) ? c : null;
        var state = Adaptive.Evaluate(Profile, Previous ?? new(), now, scene, lux, false, false,
            manual?.Brightness);
        return (state, manual?.Version ?? AppliedVersion, manual?.Until ?? default);
    }
}
public record Reading(int Id, long Assignment, decimal Actual, string Mode, bool Motion,
    bool Fault, bool SensorFault, long? Ack, long Version);
public record Frame(Guid Uid, DateTime At, int Minute, decimal Lux, Reading[] Lamps);
public record Order(int Id, long Assignment, long Command, long Version, decimal Brightness,
    string Mode, DateTime Until, bool Resuming = false, DateTime? ReceiveBefore = null)
{
    public bool AppliesTo(LampInfo lamp, long version, DateTime now) =>
        Id == lamp.Id && Assignment == lamp.Assignment && Version >= version && Until > now &&
        (ReceiveBefore == null || ReceiveBefore > now);
}
public record Reply(Order[] Orders, bool Duplicate = false);

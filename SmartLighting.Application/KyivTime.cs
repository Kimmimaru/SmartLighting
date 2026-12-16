namespace SmartLighting.Application;

public static class KyivTime
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Kyiv");
    public static DateTime Local(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);
    public static DateTime? Local(DateTime? utc) => utc.HasValue ? Local(utc.Value) : null;
    public static bool TryUtc(DateTime local, out DateTime utc)
    {
        utc = default;
        if (local.Kind != DateTimeKind.Unspecified || local.Year < 2 || local.Year >= 9999 ||
            Zone.IsInvalidTime(local) || Zone.IsAmbiguousTime(local)) return false;
        utc = TimeZoneInfo.ConvertTimeToUtc(local, Zone);
        return true;
    }
    public const string Invalid = "Перевірте час Києва. Уникайте пропущеної або повтореної години переходу на інший час.";
}

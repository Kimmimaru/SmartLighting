using SmartLighting.Domain.Entities;

namespace SmartLighting.Infrastructure.Data;

// Застосовуємо до робочих операцій. Архівні навігації та звіти читають повну історію.
public static class SensorCatalog
{
    private static readonly string[] Codes = ["LUX", "MOTION"];

    public static IQueryable<SensorType> Supported(this IQueryable<SensorType> types) =>
        types.Where(t => Codes.Contains(t.Code));

    public static IQueryable<Sensor> Supported(this IQueryable<Sensor> sensors) =>
        sensors.Where(s => Codes.Contains(s.SensorType.Code));

    public static IQueryable<SensorAssignment> Supported(this IQueryable<SensorAssignment> links) =>
        links.Where(a => Codes.Contains(a.Sensor.SensorType.Code));

    public static IQueryable<Device> Supported(this IQueryable<Device> devices) =>
        devices.Where(d => d.DeviceType != 3 || d.Sensors.Any(s => Codes.Contains(s.SensorType.Code)));

    public static bool Supports(string code) => Codes.Contains(code);
}

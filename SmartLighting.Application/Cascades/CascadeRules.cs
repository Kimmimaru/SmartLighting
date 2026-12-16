using SmartLighting.Domain.Entities;

namespace SmartLighting.Application.Cascades;

// Одні й ті самі вирази виконуються як SQL у сервісі і на граничних даних у тестах.
public static class CascadeRules
{
    public static IQueryable<LightingCommand> Blocking(this IQueryable<LightingCommand> rows,
        int[] lampIds, int? controller) => rows.Where(c =>
            (lampIds.Contains(c.LuminaireId) || (controller != null && c.LuminaireAssignment.ControllerId == controller)) &&
            (c.ExecutionStatus == "Pending" || c.ManualModeStatus == "Active"));

    public static IQueryable<LuminaireStateHistory> Outside(this IQueryable<LuminaireStateHistory> rows,
        long[] la, DateTime t) => rows.Where(s => la.Contains(s.AssignmentId) && s.DeviceMessage.OccurredAt >= t);

    public static IQueryable<EnergyConsumption> Outside(this IQueryable<EnergyConsumption> rows,
        long[] la, DateTime t) => rows.Where(e => la.Contains(e.AssignmentId) && e.IntervalEnd > t);

    public static IQueryable<LightingCommand> Outside(this IQueryable<LightingCommand> rows,
        long[] la, DateTime t) => rows.Where(c => la.Contains(c.AssignmentId) && c.CreatedAt >= t);

    public static IQueryable<CommandAcknowledgement> Outside(this IQueryable<CommandAcknowledgement> rows,
        long[] la, DateTime t) => rows.Where(a => la.Contains(a.Command.AssignmentId) &&
            (a.DeviceMessage.OccurredAt >= t || a.ExecutedAt >= t));

    public static IQueryable<Telemetry> Outside(this IQueryable<Telemetry> rows,
        IQueryable<LuminaireAssignment> assignments, long[] la, long[] sa, DateTime t) =>
        rows.Where(x => x.DeviceMessage.OccurredAt >= t &&
            (sa.Contains(x.SensorAssignmentId) || assignments.Any(l =>
                la.Contains(l.AssignmentId) && l.LuminaireId == x.SensorAssignment.LuminaireId &&
                l.ControllerId == x.DeviceMessage.ControllerId && l.ValidFrom <= x.DeviceMessage.OccurredAt &&
                (l.ValidTo == null || x.DeviceMessage.OccurredAt < l.ValidTo))));
}

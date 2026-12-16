using System.Security.Claims;
using System.Text.Json;
using SmartLighting.Domain.Entities;
using SmartLighting.Infrastructure.Data;

namespace SmartLighting.Infrastructure.Identity;

public class DomainAuditService
{
    private readonly SmartLightingDbContext _db;

    public DomainAuditService(SmartLightingDbContext db)
    {
        _db = db;
    }

    public AuditLog AddForPrincipal(
        ClaimsPrincipal principal,
        string action,
        string entityType,
        string entityId,
        object? previousValues = null,
        object? newValues = null,
        string? reason = null)
    {
        if (principal.Identity?.IsAuthenticated != true ||
            !Guid.TryParse(
                principal.FindFirstValue(
                    ClaimTypes.NameIdentifier),
                out var userId))
        {
            throw new InvalidOperationException(
                "Authenticated user required.");
        }

        var roles = principal.FindAll(ClaimTypes.Role)
            .Select(c => c.Value)
            .Distinct()
            .OrderBy(r => r)
            .ToArray();

        return _db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            ActorType = "User",
            Action = action,
            EntityType = entityType,
            EntityId = entityId,

            PreviousValues = previousValues == null
                ? null
                : JsonSerializer.Serialize(previousValues),

            NewValues = newValues == null
                ? null
                : JsonSerializer.Serialize(newValues),

            EffectiveRolesJson =
                JsonSerializer.Serialize(roles),

            Result = "Success",
            Reason = reason
        }).Entity;
    }
}

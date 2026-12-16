using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Infrastructure.Data;

namespace SmartLighting.Infrastructure.Identity;

public class AuditService
{
    private readonly SmartLightingIdentityDbContext _db;

    public AuditService(SmartLightingIdentityDbContext db)
    {
        _db = db;
    }

    public async Task WriteAsync(
        Guid? userId,
        IEnumerable<string>? roles,
        string action,
        string result,
        string? entityType = null,
        string? entityId = null,
        object? previousValues = null,
        object? newValues = null,
        string? reason = null)
    {
        string actorType = userId.HasValue
            ? "User"
            : "Unauthenticated";

        string? rolesJson = roles is null
            ? null
            : JsonSerializer.Serialize(
                roles.Distinct().OrderBy(r => r).ToArray());

        string? previousJson = previousValues is null
            ? null
            : JsonSerializer.Serialize(previousValues);

        string? newJson = newValues is null
            ? null
            : JsonSerializer.Serialize(newValues);

        await _db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO dbo.AuditLogs
            (
                UserId,
                ActorType,
                Action,
                EntityType,
                EntityId,
                PreviousValues,
                NewValues,
                EffectiveRolesJson,
                Result,
                Reason
            )
            VALUES
            (
                {userId},
                {actorType},
                {action},
                {entityType},
                {entityId},
                {previousJson},
                {newJson},
                {rolesJson},
                {result},
                {reason}
            )
            """);
    }

    public Task WriteForPrincipalAsync(
        ClaimsPrincipal principal,
        string action,
        string result,
        string? entityType = null,
        string? entityId = null,
        object? previousValues = null,
        object? newValues = null,
        string? reason = null)
    {
        if (principal.Identity?.IsAuthenticated != true ||
            !Guid.TryParse(
                principal.FindFirstValue(ClaimTypes.NameIdentifier),
                out var userId))
        {
            throw new InvalidOperationException(
                "Authenticated user required for this audit event.");
        }

        var roles = principal.FindAll(ClaimTypes.Role)
            .Select(c => c.Value)
            .ToArray();

        return WriteAsync(
            userId,
            roles,
            action,
            result,
            entityType,
            entityId,
            previousValues,
            newValues,
            reason);
    }
}
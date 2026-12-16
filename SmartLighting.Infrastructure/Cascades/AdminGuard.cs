using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Application.Cascades;
using SmartLighting.Infrastructure.Data;

namespace SmartLighting.Infrastructure.Cascades;

internal static class AdminGuard
{
    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);
    internal static string Sign(object plan) =>
        Convert.ToHexString(HMACSHA256.HashData(Key, JsonSerializer.SerializeToUtf8Bytes(plan)));

    internal static async Task<Guid> Check(SmartLightingDbContext db, ClaimsPrincipal user, bool acquire)
    {
        if (user.Identity?.IsAuthenticated != true || !user.IsInRole("Administrator") ||
            !Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
            throw new UnauthorizedAccessException();
        if (acquire)
            await db.Database.ExecuteSqlRawAsync("""
                DECLARE @result int;
                EXEC @result=sys.sp_getapplock @Resource=N'SmartLighting.Cascade',
                     @LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=10000;
                IF @result<0 THROW 51234,N'Busy',1;
                """);
        if (!await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] FROM dbo.AspNetUsers u JOIN dbo.AspNetUserRoles ur ON ur.UserId=u.Id
            JOIN dbo.AspNetRoles r ON r.Id=ur.RoleId
            WHERE u.Id={id} AND u.IsActive=1 AND r.NormalizedName='ADMINISTRATOR'
            AND DB_NAME()='SmartLightingDb_Test' AND SERVERPROPERTY('MachineName')=HOST_NAME()
            AND SERVERPROPERTY('InstanceName') IS NULL
            """).AnyAsync()) throw new UnauthorizedAccessException();
        return id;
    }
}

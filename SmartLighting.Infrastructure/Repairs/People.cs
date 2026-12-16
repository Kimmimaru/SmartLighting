using Microsoft.EntityFrameworkCore;
using SmartLighting.Infrastructure.Data;

namespace SmartLighting.Infrastructure.Repairs;

public sealed class Person
{
    public Guid Id { get; set; }
    public string Login { get; set; } = "";
    public string FullName { get; set; } = "";
    public string? Email { get; set; }
    public bool Technician { get; set; }
    public bool Dispatcher { get; set; }
}

// Read the Identity tables on the same connection and transaction as the domain write.
// Never project password hashes or authentication data.
public static class People
{
    public static IQueryable<Person> Staff(this SmartLightingDbContext db) => db.Database.SqlQueryRaw<Person>("""
        SELECT u.Id, COALESCE(u.UserName, N'') AS [Login], CONCAT(u.FirstName,N' ',u.LastName) AS FullName, u.Email,
            CAST(CASE WHEN u.IsActive=1 AND EXISTS (SELECT 1 FROM dbo.AspNetUserRoles ur
                JOIN dbo.AspNetRoles r ON r.Id=ur.RoleId WHERE ur.UserId=u.Id AND r.NormalizedName=N'TECHNICIAN')
                THEN 1 ELSE 0 END AS bit) AS Technician,
            CAST(CASE WHEN u.IsActive=1 AND EXISTS (SELECT 1 FROM dbo.AspNetUserRoles ur
                JOIN dbo.AspNetRoles r ON r.Id=ur.RoleId WHERE ur.UserId=u.Id AND r.NormalizedName=N'DISPATCHER')
                THEN 1 ELSE 0 END AS bit) AS Dispatcher
        FROM dbo.AspNetUsers u
        """);
}

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SmartLighting.Infrastructure.Data;

namespace SmartLighting.Infrastructure.Identity;

public static class IdentitySeeder
{
    public static async Task CreateAdministratorAsync(
        IServiceProvider services,
        string password)
    {
        await using var scope = services.CreateAsyncScope();

        var userManager = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var roleManager = scope.ServiceProvider
            .GetRequiredService<RoleManager<IdentityRole<Guid>>>();

        var db = scope.ServiceProvider
            .GetRequiredService<SmartLightingIdentityDbContext>();

        string[] roles =
        {
            "Administrator",
            "Dispatcher",
            "Technician"
        };

        foreach (var role in roles)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                throw new InvalidOperationException(
                    $"Required role not found: {role}");
            }

            Console.WriteLine($"Role {role}: OK");
        }

        var existingAdmin =
            await userManager.FindByNameAsync("admin");

        if (existingAdmin is not null)
        {
            if (!existingAdmin.IsActive ||
                !await userManager.IsInRoleAsync(
                    existingAdmin, "Administrator"))
            {
                throw new InvalidOperationException(
                    "Existing admin account requires manual review.");
            }

            Console.WriteLine("Administrator already exists.");
            return;
        }

        await using var transaction =
            await db.Database.BeginTransactionAsync();

        var admin = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "admin",
            Email = "admin@smartlighting.local",
            FirstName = "Системний",
            LastName = "Адміністратор",
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            LockoutEnabled = true
        };

        var result = await userManager.CreateAsync(
            admin, password);

        EnsureSuccess(result);

        result = await userManager.AddToRoleAsync(
            admin, "Administrator");

        EnsureSuccess(result);

        await transaction.CommitAsync();

        Console.WriteLine(
            "PASS — Administrator successfully created.");
    }

    private static void EnsureSuccess(IdentityResult result)
    {
        if (result.Succeeded)
            return;

        var errors = string.Join("; ",
            result.Errors.Select(e => e.Description));

        throw new InvalidOperationException(errors);
    }
}
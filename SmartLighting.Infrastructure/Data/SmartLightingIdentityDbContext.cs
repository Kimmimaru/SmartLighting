using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Infrastructure.Identity;

namespace SmartLighting.Infrastructure.Data;

public class SmartLightingIdentityDbContext
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>
{
    public SmartLightingIdentityDbContext(
        DbContextOptions<SmartLightingIdentityDbContext> options)
        : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.HasDefaultSchema("dbo");

        builder.Entity<ApplicationUser>(entity =>
        {
            entity.Property(u => u.FirstName)
                .HasMaxLength(100)
                .IsRequired();

            entity.Property(u => u.LastName)
                .HasMaxLength(100)
                .IsRequired();

            entity.Property(u => u.MiddleName)
                .HasMaxLength(100);

            entity.Property(u => u.IsActive)
                .HasDefaultValue(true);

            entity.Property(u => u.CreatedAt)
                .HasPrecision(3)
                .HasDefaultValueSql("SYSUTCDATETIME()");
        });

        builder.Entity<IdentityUserLogin<Guid>>(entity =>
        {
            entity.Property(e => e.LoginProvider)
                .HasMaxLength(128);

            entity.Property(e => e.ProviderKey)
                .HasMaxLength(128);
        });

        builder.Entity<IdentityUserToken<Guid>>(entity =>
        {
            entity.Property(e => e.LoginProvider)
                .HasMaxLength(128);

            entity.Property(e => e.Name)
                .HasMaxLength(128);
        });
    }
}
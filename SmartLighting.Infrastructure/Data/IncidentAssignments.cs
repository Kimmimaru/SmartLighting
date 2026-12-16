using Microsoft.EntityFrameworkCore;
using SmartLighting.Domain.Entities;

namespace SmartLighting.Infrastructure.Data;

public partial class SmartLightingDbContext
{
    public DbSet<IncidentAssignment> IncidentAssignments => Set<IncidentAssignment>();

    public DbSet<Notification> NotificationOutbox => Set<Notification>();
    public Task<bool> HasOutbox(CancellationToken token = default) => Database.SqlQueryRaw<bool>("""
        SELECT CAST(CASE WHEN OBJECT_ID(N'dbo.NotificationOutbox',N'U') IS NOT NULL
          AND COL_LENGTH('dbo.NotificationOutbox','RowVersion')=8
          AND (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID('dbo.NotificationOutbox'))=11
          AND (SELECT COUNT(*) FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.NotificationOutbox')
            AND name IN ('UX_NO_Event','UX_NO_Job') AND is_unique=1 AND has_filter=1 AND is_disabled=0)=2
          AND (SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID('dbo.NotificationOutbox')
            AND is_disabled=0 AND is_not_trusted=0 AND delete_referential_action=0)=3
          AND (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID('dbo.NotificationOutbox')
            AND is_disabled=0 AND is_not_trusted=0 AND name IN ('CK_NO_Source','CK_NO_State'))=2
          THEN 1 ELSE 0 END AS bit) AS [Value]
        """).SingleAsync(token);

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder)
    {
        var n = modelBuilder.Entity<Notification>();
        n.ToTable("NotificationOutbox", "dbo");
        n.HasKey(x => x.NotificationId);
        n.Property(x=>x.Kind).IsUnicode(false).HasMaxLength(16);
        n.Property(x=>x.Status).IsUnicode(false).HasMaxLength(16);
        n.Property(x=>x.Mode).IsUnicode(false).HasMaxLength(8);
        n.Property(x=>x.CreatedAt).HasPrecision(3);
        n.Property(x=>x.UpdatedAt).HasPrecision(3);
        n.Property(x=>x.RowVersion).IsRowVersion();
        n.HasOne(x=>x.Incident).WithMany().HasForeignKey(x=>x.IncidentId).OnDelete(DeleteBehavior.NoAction);
        n.HasOne(x=>x.Assignment).WithMany().HasForeignKey(x=>x.AssignmentId).OnDelete(DeleteBehavior.NoAction);
        var e = modelBuilder.Entity<IncidentAssignment>();
        e.ToTable("IncidentAssignments", "dbo");
        e.HasKey(x => x.AssignmentId);
        e.Property(x => x.Comment).HasMaxLength(1000);
        e.Property(x => x.CancelReason).HasMaxLength(500);
        e.Property(x => x.MailStatus).HasMaxLength(16).IsUnicode(false);
        e.Property(x => x.RowVersion).IsRowVersion();
        foreach (var p in e.Metadata.GetProperties().Where(p => (Nullable.GetUnderlyingType(p.ClrType) ?? p.ClrType) == typeof(DateTime)))
            p.SetPrecision(3);
        e.HasOne(x => x.Incident).WithMany().HasForeignKey(x => x.IncidentId).OnDelete(DeleteBehavior.NoAction);
        e.HasOne(x => x.Work).WithMany().HasForeignKey(x => x.MaintenanceId).OnDelete(DeleteBehavior.NoAction);
        e.HasIndex(x => x.IncidentId).IsUnique().HasFilter("[CancelledAt] IS NULL AND [ReportedAt] IS NULL");
        e.HasIndex(x => x.MaintenanceId).IsUnique().HasFilter("[MaintenanceId] IS NOT NULL");
    }

    // A catalog check is safe on installations without the optional table.
    public Task<bool> HasTasks(CancellationToken token = default) => Database.SqlQueryRaw<bool>("""
        SELECT CAST(CASE WHEN OBJECT_ID(N'dbo.IncidentAssignments', N'U') IS NOT NULL
            AND COL_LENGTH(N'dbo.IncidentAssignments',N'FailedAgainAt')=7
            AND COL_LENGTH(N'dbo.IncidentAssignments',N'RowVersion')=8
            AND EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.IncidentAssignments')
                AND name='UX_IA_Current' AND is_unique=1 AND is_disabled=0)
            AND EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID(N'dbo.IncidentAssignments')
                AND name='FK_IA_Work' AND is_disabled=0 AND is_not_trusted=0)
            THEN 1 ELSE 0 END AS bit) AS [Value]
        """).SingleAsync(token);
}

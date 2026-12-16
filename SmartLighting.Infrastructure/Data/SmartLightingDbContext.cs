using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Domain.Entities;

namespace SmartLighting.Infrastructure.Data;

public partial class SmartLightingDbContext : DbContext
{
    public SmartLightingDbContext(DbContextOptions<SmartLightingDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<AuditLog> AuditLogs { get; set; }

    public virtual DbSet<City> Cities { get; set; }

    public virtual DbSet<CommandAcknowledgement> CommandAcknowledgements { get; set; }

    public virtual DbSet<ControlOperation> ControlOperations { get; set; }

    public virtual DbSet<Controller> Controllers { get; set; }

    public virtual DbSet<Device> Devices { get; set; }

    public virtual DbSet<DeviceMessage> DeviceMessages { get; set; }

    public virtual DbSet<EnergyConsumption> EnergyConsumptions { get; set; }

    public virtual DbSet<Incident> Incidents { get; set; }

    public virtual DbSet<LightingCommand> LightingCommands { get; set; }

    public virtual DbSet<LightingGroup> LightingGroups { get; set; }

    public virtual DbSet<LightingProfile> LightingProfiles { get; set; }

    public virtual DbSet<LightingProfileVersion> LightingProfileVersions { get; set; }

    public virtual DbSet<Luminaire> Luminaires { get; set; }

    public virtual DbSet<LuminaireAssignment> LuminaireAssignments { get; set; }

    public virtual DbSet<LuminaireStateHistory> LuminaireStateHistories { get; set; }

    public virtual DbSet<MaintenanceRecord> MaintenanceRecords { get; set; }

    public virtual DbSet<Sensor> Sensors { get; set; }

    public virtual DbSet<SensorAssignment> SensorAssignments { get; set; }

    public virtual DbSet<SensorType> SensorTypes { get; set; }

    public virtual DbSet<Street> Streets { get; set; }

    public virtual DbSet<Telemetry> Telemetries { get; set; }

    public virtual DbSet<VwActiveIncident> VwActiveIncidents { get; set; }

    public virtual DbSet<VwCurrentLuminaireState> VwCurrentLuminaireStates { get; set; }

    public virtual DbSet<VwEmployeeActivity> VwEmployeeActivities { get; set; }

    public virtual DbSet<VwGroupEnergyStatistic> VwGroupEnergyStatistics { get; set; }

    public virtual DbSet<VwMaintenanceHistory> VwMaintenanceHistories { get; set; }

    public virtual DbSet<VwOperationResult> VwOperationResults { get; set; }

    public virtual DbSet<VwTelemetryDetail> VwTelemetryDetails { get; set; }

    public virtual DbSet<Zone> Zones { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.HasKey(e => e.AuditId);

            entity.HasIndex(e => new { e.ControllerId, e.CreatedAt }, "IX_Audit_ControllerTime").IsDescending(false, true);

            entity.HasIndex(e => e.CreatedAt, "IX_Audit_Time").IsDescending();

            entity.HasIndex(e => new { e.UserId, e.CreatedAt }, "IX_Audit_UserTime").IsDescending(false, true);

            entity.Property(e => e.Action).HasMaxLength(100);
            entity.Property(e => e.ActorType)
                .HasMaxLength(20)
                .IsUnicode(false);
            entity.Property(e => e.CreatedAt)
                .HasPrecision(3)
                .HasDefaultValueSql("(sysutcdatetime())", "DF_Audit_Created");
            entity.Property(e => e.EffectiveRolesJson).HasMaxLength(1000);
            entity.Property(e => e.EntityId).HasMaxLength(100);
            entity.Property(e => e.EntityType).HasMaxLength(100);
            entity.Property(e => e.Reason).HasMaxLength(1000);
            entity.Property(e => e.Result)
                .HasMaxLength(16)
                .IsUnicode(false);

            entity.HasOne(d => d.Controller).WithMany(p => p.AuditLogs)
                .HasForeignKey(d => d.ControllerId)
                .HasConstraintName("FK_Audit_Controllers");
        });

        modelBuilder.Entity<City>(entity =>
        {
            entity.HasIndex(e => new { e.CountryCode, e.Region, e.Name }, "UQ_Cities_Name").IsUnique();

            entity.Property(e => e.CountryCode)
                .HasMaxLength(2)
                .IsUnicode(false)
                .IsFixedLength()
                .HasDefaultValue("UA", "DF_Cities_Country");
            entity.Property(e => e.IsActive).HasDefaultValue(true, "DF_Cities_Active");
            entity.Property(e => e.Name).HasMaxLength(150);
            entity.Property(e => e.Region).HasMaxLength(150);
            entity.Property(e => e.TimeZoneId)
                .HasMaxLength(100)
                .HasDefaultValue("FLE Standard Time", "DF_Cities_TimeZone");
        });

        modelBuilder.Entity<CommandAcknowledgement>(entity =>
        {
            entity.HasKey(e => e.AcknowledgementId);

            entity.ToTable(tb => tb.HasTrigger("TR_Acknowledgements_Consistency"));

            entity.HasIndex(e => new { e.CommandId, e.AcknowledgementId }, "IX_Ack_Command");

            entity.HasIndex(e => e.MessageId, "UQ_Acknowledgements_Message").IsUnique();

            entity.Property(e => e.ErrorCode).HasMaxLength(50);
            entity.Property(e => e.ErrorMessage).HasMaxLength(1000);
            entity.Property(e => e.ExecutedAt).HasPrecision(3);
            entity.Property(e => e.MessageType)
                .HasMaxLength(20)
                .IsUnicode(false)
                .HasDefaultValue("Acknowledgement", "DF_Ack_Type");
            entity.Property(e => e.Result)
                .HasMaxLength(16)
                .IsUnicode(false);

            entity.HasOne(d => d.Command).WithMany(p => p.CommandAcknowledgements)
                .HasForeignKey(d => d.CommandId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Ack_Commands");

            entity.HasOne(d => d.DeviceMessage).WithMany(p => p.CommandAcknowledgements)
                .HasPrincipalKey(p => new { p.MessageId, p.MessageType })
                .HasForeignKey(d => new { d.MessageId, d.MessageType })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Ack_Messages");
        });

        modelBuilder.Entity<ControlOperation>(entity =>
        {
            entity.HasKey(e => e.OperationId);

            entity.HasIndex(e => new { e.TargetGroupId, e.CreatedAt }, "IX_Operations_GroupTime").IsDescending(false, true);

            entity.HasIndex(e => new { e.TargetLuminaireId, e.CreatedAt }, "IX_Operations_LuminaireTime").IsDescending(false, true);

            entity.HasIndex(e => new { e.InitiatedByUserId, e.CreatedAt }, "IX_Operations_UserTime").IsDescending(false, true);

            entity.Property(e => e.CreatedAt)
                .HasPrecision(3)
                .HasDefaultValueSql("(sysutcdatetime())", "DF_Operations_Created");
            entity.Property(e => e.ExpiresAt).HasPrecision(3);
            entity.Property(e => e.OperationType)
                .HasMaxLength(20)
                .IsUnicode(false);
            entity.Property(e => e.Reason).HasMaxLength(200);
            entity.Property(e => e.RequestedBrightness).HasColumnType("decimal(5, 2)");
            entity.Property(e => e.Source)
                .HasMaxLength(20)
                .IsUnicode(false)
                .HasComputedColumnSql("(CONVERT([varchar](20),case when [OperationType]='ApplyAuto' then 'Automatic' else 'Manual' end))", false);

            entity.HasOne(d => d.TargetGroup).WithMany(p => p.ControlOperations)
                .HasForeignKey(d => d.TargetGroupId)
                .HasConstraintName("FK_Operations_Groups");

            entity.HasOne(d => d.TargetLuminaire).WithMany(p => p.ControlOperations)
                .HasForeignKey(d => d.TargetLuminaireId)
                .HasConstraintName("FK_Operations_Luminaires");
        });

        modelBuilder.Entity<Controller>(entity =>
        {
            entity.HasKey(e => e.DeviceId);

            entity.Property(e => e.DeviceId).ValueGeneratedNever();
            entity.Property(e => e.CredentialHash).HasMaxLength(512);
            entity.Property(e => e.CredentialRevokedAt).HasPrecision(3);
            entity.Property(e => e.DeviceType).HasDefaultValue((byte)1, "DF_Controllers_Type");
            entity.Property(e => e.FirmwareVersion).HasMaxLength(50);
            entity.Property(e => e.LastSeenAt).HasPrecision(3);

            entity.HasOne(d => d.Device).WithMany(p => p.Controllers)
                .HasPrincipalKey(p => new { p.DeviceId, p.DeviceType })
                .HasForeignKey(d => new { d.DeviceId, d.DeviceType })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Controllers_Devices");
        });

        modelBuilder.Entity<Device>(entity =>
        {
            entity.HasIndex(e => new { e.DeviceType, e.IsActive }, "IX_Devices_TypeActive");

            entity.HasIndex(e => e.DeviceCode, "UQ_Devices_Code").IsUnique();

            entity.HasIndex(e => new { e.DeviceId, e.DeviceType }, "UQ_Devices_Type").IsUnique();

            entity.Property(e => e.DeactivatedAt).HasPrecision(3);
            entity.Property(e => e.DeviceCode).HasMaxLength(50);
            entity.Property(e => e.IsActive).HasComputedColumnSql("(CONVERT([bit],case when [DeactivatedAt] IS NULL then (1) else (0) end))", false);
            entity.Property(e => e.IsSimulated).HasDefaultValue(true, "DF_Devices_Simulated");
            entity.Property(e => e.Model).HasMaxLength(150);
            entity.Property(e => e.Name).HasMaxLength(150);
            entity.Property(e => e.RegisteredAt)
                .HasPrecision(3)
                .HasDefaultValueSql("(sysutcdatetime())", "DF_Devices_Registered");
            entity.Property(e => e.SerialNumber).HasMaxLength(100);
        });

        modelBuilder.Entity<DeviceMessage>(entity =>
        {
            entity.HasKey(e => e.MessageId);

            entity.ToTable(tb => tb.HasTrigger("TR_DeviceMessages_Immutable"));

            entity.HasIndex(e => new { e.ControllerId, e.ReceivedAt }, "IX_Messages_ControllerReceived").IsDescending(false, true);

            entity.HasIndex(e => e.ReceivedAt, "IX_Messages_Received");

            entity.HasIndex(e => new { e.SourceDeviceId, e.OccurredAt, e.MessageId }, "IX_Messages_SourceOccurred").IsDescending(false, true, true);

            entity.HasIndex(e => new { e.MessageId, e.MessageType }, "UQ_Messages_IdType").IsUnique();

            entity.HasIndex(e => e.MessageUid, "UQ_Messages_Uid").IsUnique();

            entity.Property(e => e.MessageType)
                .HasMaxLength(20)
                .IsUnicode(false);
            entity.Property(e => e.OccurredAt).HasPrecision(3);
            entity.Property(e => e.PayloadHash)
                .HasMaxLength(32)
                .IsFixedLength();
            entity.Property(e => e.ProcessingStatus)
                .HasMaxLength(16)
                .IsUnicode(false);
            entity.Property(e => e.ReceivedAt)
                .HasPrecision(3)
                .HasDefaultValueSql("(sysutcdatetime())", "DF_Messages_Received");
            entity.Property(e => e.RejectionReason).HasMaxLength(500);

            entity.HasOne(d => d.Controller).WithMany(p => p.DeviceMessages)
                .HasForeignKey(d => d.ControllerId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Messages_Controllers");

            entity.HasOne(d => d.SourceDevice).WithMany(p => p.DeviceMessages)
                .HasForeignKey(d => d.SourceDeviceId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Messages_Devices");
        });

        modelBuilder.Entity<EnergyConsumption>(entity =>
        {
            entity.HasKey(e => e.EnergyRecordId);

            entity.ToTable("EnergyConsumption", tb => tb.HasTrigger("TR_EnergyConsumption_Intervals"));

            entity.HasIndex(e => new { e.IntervalStart, e.IntervalEnd }, "IX_Energy_Period");

            entity.HasIndex(e => new { e.AssignmentId, e.IntervalStart }, "UX_Energy_PeriodStart").IsUnique();

            entity.Property(e => e.BaselineEnergyKwh)
                .HasColumnType("decimal(19, 9)")
                .HasColumnName("BaselineEnergyKWh");
            entity.Property(e => e.DataQuality)
                .HasMaxLength(16)
                .IsUnicode(false);
            entity.Property(e => e.EnergyKwh)
                .HasColumnType("decimal(19, 9)")
                .HasColumnName("EnergyKWh");
            entity.Property(e => e.IntervalEnd).HasPrecision(3);
            entity.Property(e => e.IntervalStart).HasPrecision(3);
            entity.Property(e => e.Source)
                .HasMaxLength(16)
                .IsUnicode(false);
            entity.Property(e => e.UpdatedAt)
                .HasPrecision(3)
                .HasDefaultValueSql("(sysutcdatetime())", "DF_Energy_Updated");

            entity.HasOne(d => d.Assignment).WithMany(p => p.EnergyConsumptions)
                .HasForeignKey(d => d.AssignmentId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Energy_Assignments");
        });

        modelBuilder.Entity<Incident>(entity =>
        {
            entity.HasIndex(e => new { e.DeviceId, e.OpenedAt }, "IX_Incidents_DeviceTime").IsDescending(false, true);

            entity.HasIndex(e => e.OpenedAt, "IX_Incidents_OpenedTime").IsDescending();

            entity.HasIndex(e => new { e.IncidentId, e.DeviceId }, "UQ_Incidents_Device").IsUnique();

            entity.HasIndex(e => new { e.DeviceId, e.CauseKey }, "UX_Incidents_OpenCause")
                .IsUnique()
                .HasFilter("([ResolvedAt] IS NULL)");

            entity.Property(e => e.AcknowledgedAt).HasPrecision(3);
            entity.Property(e => e.CauseKey).HasMaxLength(100);
            entity.Property(e => e.Description).HasMaxLength(1000);
            entity.Property(e => e.IncidentType)
                .HasMaxLength(32)
                .IsUnicode(false);
            entity.Property(e => e.LastDetectedAt).HasPrecision(3);
            entity.Property(e => e.OccurrenceCount).HasDefaultValue(1, "DF_Incidents_Count");
            entity.Property(e => e.OpenedAt).HasPrecision(3);
            entity.Property(e => e.ResolutionDetails).HasMaxLength(1000);
            entity.Property(e => e.ResolvedAt).HasPrecision(3);
            entity.Property(e => e.RowVersion)
                .IsRowVersion()
                .IsConcurrencyToken();
            entity.Property(e => e.Severity)
                .HasMaxLength(16)
                .IsUnicode(false);

            entity.HasOne(d => d.Device).WithMany(p => p.Incidents)
                .HasForeignKey(d => d.DeviceId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Incidents_Devices");

            entity.HasOne(d => d.OpenedByMessage).WithMany(p => p.IncidentOpenedByMessages)
                .HasForeignKey(d => d.OpenedByMessageId)
                .HasConstraintName("FK_Incidents_OpenedMessage");

            entity.HasOne(d => d.ResolutionMessage).WithMany(p => p.IncidentResolutionMessages)
                .HasForeignKey(d => d.ResolutionMessageId)
                .HasConstraintName("FK_Incidents_ResolvedMessage");
        });

        modelBuilder.Entity<LightingCommand>(entity =>
        {
            entity.HasKey(e => e.CommandId);

            entity.HasIndex(e => e.AssignmentId, "IX_Commands_Assignment");

            entity.HasIndex(e => new { e.ExecutionStatus, e.ValidUntil }, "IX_Commands_Pending");

            entity.HasIndex(e => new { e.CommandId, e.LuminaireId }, "UQ_Commands_IdLamp").IsUnique();

            entity.HasIndex(e => new { e.OperationId, e.LuminaireId }, "UQ_Commands_OperationLamp").IsUnique();

            entity.HasIndex(e => new { e.LuminaireId, e.CommandVersion }, "UQ_Commands_Version").IsUnique();

            entity.HasIndex(e => e.LuminaireId, "UX_Commands_ActiveManual")
                .IsUnique()
                .HasFilter("([ManualModeStatus]='Active')");

            entity.Property(e => e.CompletedAt).HasPrecision(3);
            entity.Property(e => e.CreatedAt)
                .HasPrecision(3)
                .HasDefaultValueSql("(sysutcdatetime())", "DF_Commands_Created");
            entity.Property(e => e.ErrorMessage).HasMaxLength(1000);
            entity.Property(e => e.ExecutionStatus)
                .HasMaxLength(16)
                .IsUnicode(false)
                .HasDefaultValue("Pending", "DF_Commands_Status");
            entity.Property(e => e.ManualEndedAt).HasPrecision(3);
            entity.Property(e => e.ManualModeStatus)
                .HasMaxLength(16)
                .IsUnicode(false);
            entity.Property(e => e.RowVersion)
                .IsRowVersion()
                .IsConcurrencyToken();
            entity.Property(e => e.SentAt).HasPrecision(3);
            entity.Property(e => e.TargetBrightness).HasColumnType("decimal(5, 2)");
            entity.Property(e => e.TargetMode)
                .HasMaxLength(16)
                .IsUnicode(false);
            entity.Property(e => e.TransitionReason)
                .HasMaxLength(40)
                .IsUnicode(false);
            entity.Property(e => e.ValidUntil).HasPrecision(3);

            entity.HasOne(d => d.Operation).WithMany(p => p.LightingCommands)
                .HasForeignKey(d => d.OperationId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Commands_Operations");

            entity.HasOne(d => d.ProfileVersion).WithMany(p => p.LightingCommands)
                .HasForeignKey(d => d.ProfileVersionId)
                .HasConstraintName("FK_Commands_ProfileVersion");

            entity.HasOne(d => d.LuminaireAssignment).WithMany(p => p.LightingCommands)
                .HasPrincipalKey(p => new { p.AssignmentId, p.LuminaireId })
                .HasForeignKey(d => new { d.AssignmentId, d.LuminaireId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Commands_AssignmentLuminaire");
        });

        modelBuilder.Entity<LightingGroup>(entity =>
        {
            entity.HasKey(e => e.GroupId);

            entity.ToTable(tb => tb.HasTrigger("TR_Groups_ZoneImmutable"));

            entity.HasIndex(e => e.ProfileId, "IX_Groups_Profile");

            entity.HasIndex(e => new { e.ZoneId, e.Name }, "UQ_Groups_Name").IsUnique();

            entity.HasIndex(e => new { e.GroupId, e.ZoneId }, "UQ_Groups_Zone").IsUnique();

            entity.Property(e => e.Description).HasMaxLength(1000);
            entity.Property(e => e.IsActive).HasDefaultValue(true, "DF_Groups_Active");
            entity.Property(e => e.Name).HasMaxLength(150);

            entity.HasOne(d => d.Profile).WithMany(p => p.LightingGroups)
                .HasForeignKey(d => d.ProfileId)
                .HasConstraintName("FK_Groups_Profiles");

            entity.HasOne(d => d.Zone).WithMany(p => p.LightingGroups)
                .HasForeignKey(d => d.ZoneId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Groups_Zones");
        });

        modelBuilder.Entity<LightingProfile>(entity =>
        {
            entity.HasKey(e => e.ProfileId);

            entity.HasIndex(e => e.Name, "UQ_Profiles_Name").IsUnique();

            entity.HasIndex(e => e.IsDefault, "UX_Profiles_Default")
                .IsUnique()
                .HasFilter("([IsDefault]=(1))");

            entity.Property(e => e.CreatedAt)
                .HasPrecision(3)
                .HasDefaultValueSql("(sysutcdatetime())", "DF_Profiles_Created");
            entity.Property(e => e.Description).HasMaxLength(1000);
            entity.Property(e => e.IsActive).HasDefaultValue(true, "DF_Profiles_Active");
            entity.Property(e => e.Name).HasMaxLength(150);
        });

        modelBuilder.Entity<LightingProfileVersion>(entity =>
        {
            entity.HasKey(e => e.ProfileVersionId);

            entity.ToTable(tb => tb.HasTrigger("TR_ProfileVersions_Immutable"));

            entity.HasIndex(e => new { e.ProfileId, e.VersionNumber }, "UQ_ProfileVersions_Number").IsUnique();

            entity.Property(e => e.BaseBrightness).HasColumnType("decimal(5, 2)");
            entity.Property(e => e.CreatedAt)
                .HasPrecision(3)
                .HasDefaultValueSql("(sysutcdatetime())", "DF_ProfileVersions_Created");
            entity.Property(e => e.DayBrightness).HasColumnType("decimal(5, 2)");
            entity.Property(e => e.FallbackDayBrightness).HasColumnType("decimal(5, 2)");
            entity.Property(e => e.FallbackNightBrightness).HasColumnType("decimal(5, 2)");
            entity.Property(e => e.FallbackNightEnd).HasPrecision(0);
            entity.Property(e => e.FallbackNightStart).HasPrecision(0);
            entity.Property(e => e.LuxOffThreshold).HasColumnType("decimal(10, 3)");
            entity.Property(e => e.LuxOnThreshold).HasColumnType("decimal(10, 3)");
            entity.Property(e => e.MotionBrightness).HasColumnType("decimal(5, 2)");
            entity.Property(e => e.TelemetryStaleSeconds).HasDefaultValue(30, "DF_ProfileVersions_Stale");

            entity.HasOne(d => d.Profile).WithMany(p => p.LightingProfileVersions)
                .HasForeignKey(d => d.ProfileId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_ProfileVersions_Profiles");
        });

        modelBuilder.Entity<Luminaire>(entity =>
        {
            entity.HasKey(e => e.DeviceId);

            entity.Property(e => e.DeviceId).ValueGeneratedNever();
            entity.Property(e => e.DeviceType).HasDefaultValue((byte)2, "DF_Luminaires_Type");
            entity.Property(e => e.RatedPowerW).HasColumnType("decimal(10, 3)");
            entity.Property(e => e.RowVersion)
                .IsRowVersion()
                .IsConcurrencyToken();

            entity.HasOne(d => d.Device).WithMany(p => p.Luminaires)
                .HasPrincipalKey(p => new { p.DeviceId, p.DeviceType })
                .HasForeignKey(d => new { d.DeviceId, d.DeviceType })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Luminaires_Devices");
        });

        modelBuilder.Entity<LuminaireAssignment>(entity =>
        {
            entity.HasKey(e => e.AssignmentId);

            entity.ToTable(tb => tb.HasTrigger("TR_LuminaireAssignments_Intervals"));

            entity.HasIndex(e => new { e.ControllerId, e.ValidFrom, e.ValidTo }, "IX_LA_ControllerPeriod");

            entity.HasIndex(e => e.EffectiveProfileVersionId, "IX_LA_EffectiveVersion");

            entity.HasIndex(e => new { e.ZoneId, e.GroupId, e.ValidFrom, e.ValidTo }, "IX_LA_ZoneGroupPeriod");

            entity.HasIndex(e => new { e.AssignmentId, e.LuminaireId }, "UQ_LA_Luminaire").IsUnique();

            entity.HasIndex(e => e.LuminaireId, "UX_LA_Current")
                .IsUnique()
                .HasFilter("([ValidTo] IS NULL)");

            entity.HasIndex(e => new { e.LuminaireId, e.ValidFrom }, "UX_LA_PeriodStart").IsUnique();

            entity.Property(e => e.AddressHint).HasMaxLength(300);
            entity.Property(e => e.Latitude).HasColumnType("decimal(9, 6)");
            entity.Property(e => e.LocationSource)
                .HasMaxLength(20)
                .IsUnicode(false)
                .HasDefaultValue("Simulated", "DF_LA_LocationSource");
            entity.Property(e => e.Longitude).HasColumnType("decimal(9, 6)");
            entity.Property(e => e.RatedPowerAtAssignmentW).HasColumnType("decimal(10, 3)");
            entity.Property(e => e.ValidFrom).HasPrecision(3);
            entity.Property(e => e.ValidTo).HasPrecision(3);

            entity.HasOne(d => d.Controller).WithMany(p => p.LuminaireAssignments)
                .HasForeignKey(d => d.ControllerId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_LA_Controllers");

            entity.HasOne(d => d.EffectiveProfileVersion).WithMany(p => p.LuminaireAssignments)
                .HasForeignKey(d => d.EffectiveProfileVersionId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_LA_EffectiveVersion");

            entity.HasOne(d => d.IndividualProfile).WithMany(p => p.LuminaireAssignments)
                .HasForeignKey(d => d.IndividualProfileId)
                .HasConstraintName("FK_LA_IndividualProfile");

            entity.HasOne(d => d.Luminaire)
                .WithMany(p => p.LuminaireAssignments)
                .HasForeignKey(d => d.LuminaireId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_LA_Luminaires");

            entity.HasOne(d => d.Zone).WithMany(p => p.LuminaireAssignments)
                .HasForeignKey(d => d.ZoneId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_LA_Zones");

            entity.HasOne(d => d.LightingGroup).WithMany(p => p.LuminaireAssignments)
                .HasPrincipalKey(p => new { p.GroupId, p.ZoneId })
                .HasForeignKey(d => new { d.GroupId, d.ZoneId })
                .HasConstraintName("FK_LA_GroupZone");
        });

        modelBuilder.Entity<LuminaireStateHistory>(entity =>
        {
            entity.HasKey(e => e.StateId);

            entity.ToTable("LuminaireStateHistory", tb => tb.HasTrigger("TR_States_Consistency"));

            entity.HasIndex(e => new { e.AssignmentId, e.IsCurrentEligible, e.MessageId }, "IX_States_AssignmentEligible").IsDescending(false, false, true);

            entity.HasIndex(e => e.CommandId, "IX_States_Command");

            entity.HasIndex(e => e.MessageId, "UQ_States_Message").IsUnique();

            entity.Property(e => e.ActualBrightness).HasColumnType("decimal(5, 2)");
            entity.Property(e => e.ControlMode)
                .HasMaxLength(16)
                .IsUnicode(false);
            entity.Property(e => e.DataQuality)
                .HasMaxLength(16)
                .IsUnicode(false);
            entity.Property(e => e.HealthStatus)
                .HasMaxLength(16)
                .IsUnicode(false);
            entity.Property(e => e.MessageType)
                .HasMaxLength(20)
                .IsUnicode(false);
            entity.Property(e => e.TransitionReason)
                .HasMaxLength(40)
                .IsUnicode(false);

            entity.HasOne(d => d.Assignment).WithMany(p => p.LuminaireStateHistories)
                .HasForeignKey(d => d.AssignmentId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_States_Assignment");

            entity.HasOne(d => d.Command).WithMany(p => p.LuminaireStateHistories)
                .HasForeignKey(d => d.CommandId)
                .HasConstraintName("FK_States_Command");

            entity.HasOne(d => d.ProfileVersion).WithMany(p => p.LuminaireStateHistories)
                .HasForeignKey(d => d.ProfileVersionId)
                .HasConstraintName("FK_States_ProfileVersion");

            entity.HasOne(d => d.DeviceMessage).WithMany(p => p.LuminaireStateHistories)
                .HasPrincipalKey(p => new { p.MessageId, p.MessageType })
                .HasForeignKey(d => new { d.MessageId, d.MessageType })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_States_Messages");
        });

        modelBuilder.Entity<MaintenanceRecord>(entity =>
        {
            entity.HasKey(e => e.MaintenanceId);

            entity.HasIndex(e => new { e.DeviceId, e.PerformedAt }, "IX_Maintenance_DeviceTime").IsDescending(false, true);

            entity.HasIndex(e => e.IncidentId, "IX_Maintenance_Incident");

            entity.HasIndex(e => new { e.TechnicianUserId, e.PerformedAt }, "IX_Maintenance_UserTime").IsDescending(false, true);

            entity.Property(e => e.CreatedAt)
                .HasPrecision(3)
                .HasDefaultValueSql("(sysutcdatetime())", "DF_Maintenance_Created");
            entity.Property(e => e.Description).HasMaxLength(2000);
            entity.Property(e => e.PerformedAt).HasPrecision(3);
            entity.Property(e => e.Result).HasMaxLength(1000);
            entity.Property(e => e.RowVersion)
                .IsRowVersion()
                .IsConcurrencyToken();
            entity.Property(e => e.UpdatedAt).HasPrecision(3);
            entity.Property(e => e.WorkType).HasMaxLength(100);

            entity.HasOne(d => d.Device).WithMany(p => p.MaintenanceRecords)
                .HasForeignKey(d => d.DeviceId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Maintenance_Device");

            entity.HasOne(d => d.Incident).WithMany(p => p.MaintenanceRecords)
                .HasPrincipalKey(p => new { p.IncidentId, p.DeviceId })
                .HasForeignKey(d => new { d.IncidentId, d.DeviceId })
                .HasConstraintName("FK_Maintenance_IncidentDevice");
        });

        modelBuilder.Entity<Sensor>(entity =>
        {
            entity.HasKey(e => e.DeviceId);

            entity.HasIndex(e => e.SensorTypeId, "IX_Sensors_Type");

            entity.Property(e => e.DeviceId).ValueGeneratedNever();
            entity.Property(e => e.DeviceType).HasDefaultValue((byte)3, "DF_Sensors_Type");
            entity.Property(e => e.MaxValue).HasColumnType("decimal(19, 6)");
            entity.Property(e => e.MinValue).HasColumnType("decimal(19, 6)");
            entity.Property(e => e.SamplingIntervalSeconds).HasDefaultValue(10, "DF_Sensors_Interval");

            entity.HasOne(d => d.SensorType).WithMany(p => p.Sensors)
                .HasForeignKey(d => d.SensorTypeId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Sensors_Types");

            entity.HasOne(d => d.Device).WithMany(p => p.Sensors)
                .HasPrincipalKey(p => new { p.DeviceId, p.DeviceType })
                .HasForeignKey(d => new { d.DeviceId, d.DeviceType })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Sensors_Devices");
        });

        modelBuilder.Entity<SensorAssignment>(entity =>
        {
            entity.ToTable(tb => tb.HasTrigger("TR_SensorAssignments_Intervals"));

            entity.HasIndex(e => new { e.LuminaireId, e.ValidFrom, e.ValidTo }, "IX_SA_LuminairePeriod");

            entity.HasIndex(e => e.SensorId, "UX_SA_Current")
                .IsUnique()
                .HasFilter("([ValidTo] IS NULL)");

            entity.HasIndex(e => new { e.SensorId, e.ValidFrom }, "UX_SA_PeriodStart").IsUnique();

            entity.Property(e => e.ValidFrom).HasPrecision(3);
            entity.Property(e => e.ValidTo).HasPrecision(3);

            entity.HasOne(d => d.Luminaire).WithMany(p => p.SensorAssignments)
                .HasForeignKey(d => d.LuminaireId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_SA_Luminaires");

            entity.HasOne(d => d.Sensor)
                .WithMany(p => p.SensorAssignments)
                .HasForeignKey(d => d.SensorId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_SA_Sensors");
        });

        modelBuilder.Entity<SensorType>(entity =>
        {
            entity.HasIndex(e => e.Code, "UQ_SensorTypes_Code").IsUnique();

            entity.Property(e => e.Code)
                .HasMaxLength(30)
                .IsUnicode(false);
            entity.Property(e => e.Description).HasMaxLength(500);
            entity.Property(e => e.Name).HasMaxLength(100);
            entity.Property(e => e.Unit).HasMaxLength(20);
        });

        modelBuilder.Entity<Street>(entity =>
        {
            entity.HasIndex(e => new { e.StreetId, e.CityId }, "UQ_Streets_City").IsUnique();

            entity.HasIndex(e => new { e.CityId, e.Name }, "UQ_Streets_Name").IsUnique();

            entity.Property(e => e.IsActive).HasDefaultValue(true, "DF_Streets_Active");
            entity.Property(e => e.Name).HasMaxLength(200);

            entity.HasOne(d => d.City).WithMany(p => p.Streets)
                .HasForeignKey(d => d.CityId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Streets_Cities");
        });

        modelBuilder.Entity<Telemetry>(entity =>
        {
            entity.HasKey(e => e.MessageId);

            entity.ToTable("Telemetry", tb => tb.HasTrigger("TR_Telemetry_Consistency"));

            entity.HasIndex(e => new { e.SensorAssignmentId, e.MessageId }, "IX_Telemetry_Assignment").IsDescending(false, true);

            entity.Property(e => e.MessageId).ValueGeneratedNever();
            entity.Property(e => e.MessageType)
                .HasMaxLength(20)
                .IsUnicode(false)
                .HasDefaultValue("Telemetry", "DF_Telemetry_Type");
            entity.Property(e => e.Value).HasColumnType("decimal(19, 6)");

            entity.HasOne(d => d.SensorAssignment).WithMany(p => p.Telemetries)
                .HasForeignKey(d => d.SensorAssignmentId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Telemetry_SA");

            entity.HasOne(d => d.DeviceMessage).WithMany(p => p.Telemetries)
                .HasPrincipalKey(p => new { p.MessageId, p.MessageType })
                .HasForeignKey(d => new { d.MessageId, d.MessageType })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Telemetry_Messages");
        });

        modelBuilder.Entity<VwActiveIncident>(entity =>
        {
            entity
                .HasNoKey()
                .ToView("vw_ActiveIncidents");

            entity.Property(e => e.AcknowledgedAt).HasPrecision(3);
            entity.Property(e => e.CauseKey).HasMaxLength(100);
            entity.Property(e => e.Description).HasMaxLength(1000);
            entity.Property(e => e.DeviceCode).HasMaxLength(50);
            entity.Property(e => e.DeviceName).HasMaxLength(150);
            entity.Property(e => e.IncidentType)
                .HasMaxLength(32)
                .IsUnicode(false);
            entity.Property(e => e.LastDetectedAt).HasPrecision(3);
            entity.Property(e => e.NotificationStatus)
                .HasMaxLength(12)
                .IsUnicode(false);
            entity.Property(e => e.OpenedAt).HasPrecision(3);
            entity.Property(e => e.Severity)
                .HasMaxLength(16)
                .IsUnicode(false);
        });

        modelBuilder.Entity<VwCurrentLuminaireState>(entity =>
        {
            entity
                .HasNoKey()
                .ToView("vw_CurrentLuminaireStates");

            entity.Property(e => e.ActualBrightness).HasColumnType("decimal(5, 2)");
            entity.Property(e => e.AddressHint).HasMaxLength(300);
            entity.Property(e => e.CityName).HasMaxLength(150);
            entity.Property(e => e.ControllerConnectionStatus)
                .HasMaxLength(10)
                .IsUnicode(false);
            entity.Property(e => e.ControllerLastSeenAt).HasPrecision(3);
            entity.Property(e => e.DeviceCode).HasMaxLength(50);
            entity.Property(e => e.GroupName).HasMaxLength(150);
            entity.Property(e => e.LastCommandStatus)
                .HasMaxLength(16)
                .IsUnicode(false);
            entity.Property(e => e.LastCommandValidUntil).HasPrecision(3);
            entity.Property(e => e.LastKnownBrightness).HasColumnType("decimal(5, 2)");
            entity.Property(e => e.LastKnownHealthStatus)
                .HasMaxLength(16)
                .IsUnicode(false);
            entity.Property(e => e.LastKnownMode)
                .HasMaxLength(16)
                .IsUnicode(false);
            entity.Property(e => e.LastRequestedBrightness).HasColumnType("decimal(5, 2)");
            entity.Property(e => e.LastRequestedMode)
                .HasMaxLength(16)
                .IsUnicode(false);
            entity.Property(e => e.LastStateAt).HasPrecision(3);
            entity.Property(e => e.LastStateReceivedAt).HasPrecision(3);
            entity.Property(e => e.Latitude).HasColumnType("decimal(9, 6)");
            entity.Property(e => e.Longitude).HasColumnType("decimal(9, 6)");
            entity.Property(e => e.ManualModeStatus)
                .HasMaxLength(16)
                .IsUnicode(false);
            entity.Property(e => e.Name).HasMaxLength(150);
            entity.Property(e => e.StateFreshness)
                .HasMaxLength(7)
                .IsUnicode(false);
            entity.Property(e => e.StreetName).HasMaxLength(200);
            entity.Property(e => e.ZoneName).HasMaxLength(200);
        });

        modelBuilder.Entity<VwEmployeeActivity>(entity =>
        {
            entity
                .HasNoKey()
                .ToView("vw_EmployeeActivity");

            entity.Property(e => e.FirstName).HasMaxLength(100);
            entity.Property(e => e.LastName).HasMaxLength(100);
            entity.Property(e => e.MiddleName).HasMaxLength(100);
        });

        modelBuilder.Entity<VwGroupEnergyStatistic>(entity =>
        {
            entity
                .HasNoKey()
                .ToView("vw_GroupEnergyStatistics");

            entity.Property(e => e.CalculatedEnergyKwh)
                .HasColumnType("decimal(38, 9)")
                .HasColumnName("CalculatedEnergyKWh");
            entity.Property(e => e.ComparableBaselineKwh)
                .HasColumnType("decimal(38, 9)")
                .HasColumnName("ComparableBaselineKWh");
            entity.Property(e => e.ComparableEnergyKwh)
                .HasColumnType("decimal(38, 9)")
                .HasColumnName("ComparableEnergyKWh");
            entity.Property(e => e.KnownEnergyKwh)
                .HasColumnType("decimal(38, 9)")
                .HasColumnName("KnownEnergyKWh");
            entity.Property(e => e.MeasuredEnergyKwh)
                .HasColumnType("decimal(38, 9)")
                .HasColumnName("MeasuredEnergyKWh");
        });

        modelBuilder.Entity<VwMaintenanceHistory>(entity =>
        {
            entity
                .HasNoKey()
                .ToView("vw_MaintenanceHistory");

            entity.Property(e => e.CreatedAt).HasPrecision(3);
            entity.Property(e => e.Description).HasMaxLength(2000);
            entity.Property(e => e.DeviceCode).HasMaxLength(50);
            entity.Property(e => e.DeviceName).HasMaxLength(150);
            entity.Property(e => e.FirstName).HasMaxLength(100);
            entity.Property(e => e.LastName).HasMaxLength(100);
            entity.Property(e => e.MiddleName).HasMaxLength(100);
            entity.Property(e => e.PerformedAt).HasPrecision(3);
            entity.Property(e => e.Result).HasMaxLength(1000);
            entity.Property(e => e.UpdatedAt).HasPrecision(3);
            entity.Property(e => e.WorkType).HasMaxLength(100);
        });

        modelBuilder.Entity<VwOperationResult>(entity =>
        {
            entity
                .HasNoKey()
                .ToView("vw_OperationResults");

            entity.Property(e => e.CreatedAt).HasPrecision(3);
            entity.Property(e => e.ExpiresAt).HasPrecision(3);
            entity.Property(e => e.OperationStatus)
                .HasMaxLength(12)
                .IsUnicode(false);
            entity.Property(e => e.OperationType)
                .HasMaxLength(20)
                .IsUnicode(false);
            entity.Property(e => e.RequestedBrightness).HasColumnType("decimal(5, 2)");
            entity.Property(e => e.Source)
                .HasMaxLength(20)
                .IsUnicode(false);
        });

        modelBuilder.Entity<VwTelemetryDetail>(entity =>
        {
            entity
                .HasNoKey()
                .ToView("vw_TelemetryDetails");

            entity.Property(e => e.MeasuredAt).HasPrecision(3);
            entity.Property(e => e.QualityStatus)
                .HasMaxLength(16)
                .IsUnicode(false);
            entity.Property(e => e.ReceivedAt).HasPrecision(3);
            entity.Property(e => e.Value).HasColumnType("decimal(19, 6)");
        });

        modelBuilder.Entity<Zone>(entity =>
        {
            entity.ToTable(tb => tb.HasTrigger("TR_Zones_GeographyImmutable"));

            entity.HasIndex(e => new { e.StreetId, e.CityId }, "IX_Zones_Street");

            entity.HasIndex(e => new { e.CityId, e.Name }, "UQ_Zones_Name").IsUnique();

            entity.Property(e => e.AddressHint).HasMaxLength(300);
            entity.Property(e => e.CenterLatitude).HasColumnType("decimal(9, 6)");
            entity.Property(e => e.CenterLongitude).HasColumnType("decimal(9, 6)");
            entity.Property(e => e.Description).HasMaxLength(1000);
            entity.Property(e => e.IsActive).HasDefaultValue(true, "DF_Zones_Active");
            entity.Property(e => e.Name).HasMaxLength(200);

            entity.HasOne(d => d.City).WithMany(p => p.Zones)
                .HasForeignKey(d => d.CityId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Zones_Cities");

            entity.HasOne(d => d.Street).WithMany(p => p.Zones)
                .HasPrincipalKey(p => new { p.StreetId, p.CityId })
                .HasForeignKey(d => new { d.StreetId, d.CityId })
                .HasConstraintName("FK_Zones_StreetCity");
        });

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}

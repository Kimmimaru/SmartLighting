using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class Controller
{
    public int DeviceId { get; set; }

    public byte DeviceType { get; set; }

    public string? CredentialHash { get; set; }

    public DateTime? CredentialRevokedAt { get; set; }

    public string? FirmwareVersion { get; set; }

    public DateTime? LastSeenAt { get; set; }

    public virtual ICollection<AuditLog> AuditLogs { get; set; } = new List<AuditLog>();

    public virtual Device Device { get; set; } = null!;

    public virtual ICollection<DeviceMessage> DeviceMessages { get; set; } = new List<DeviceMessage>();

    public virtual ICollection<LuminaireAssignment> LuminaireAssignments { get; set; } = new List<LuminaireAssignment>();
}

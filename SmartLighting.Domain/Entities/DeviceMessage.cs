using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class DeviceMessage
{
    public long MessageId { get; set; }

    public Guid MessageUid { get; set; }

    public int ControllerId { get; set; }

    public int SourceDeviceId { get; set; }

    public string MessageType { get; set; } = null!;

    public DateTime OccurredAt { get; set; }

    public DateTime ReceivedAt { get; set; }

    public string ProcessingStatus { get; set; } = null!;

    public byte[] PayloadHash { get; set; } = null!;

    public string? RejectionReason { get; set; }

    public virtual ICollection<CommandAcknowledgement> CommandAcknowledgements { get; set; } = new List<CommandAcknowledgement>();

    public virtual Controller Controller { get; set; } = null!;

    public virtual ICollection<Incident> IncidentOpenedByMessages { get; set; } = new List<Incident>();

    public virtual ICollection<Incident> IncidentResolutionMessages { get; set; } = new List<Incident>();

    public virtual ICollection<LuminaireStateHistory> LuminaireStateHistories { get; set; } = new List<LuminaireStateHistory>();

    public virtual Device SourceDevice { get; set; } = null!;

    public virtual ICollection<Telemetry> Telemetries { get; set; } = new List<Telemetry>();
}

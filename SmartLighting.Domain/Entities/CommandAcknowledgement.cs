using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class CommandAcknowledgement
{
    public long AcknowledgementId { get; set; }

    public long CommandId { get; set; }

    public long MessageId { get; set; }

    public string MessageType { get; set; } = null!;

    public string Result { get; set; } = null!;

    public DateTime? ExecutedAt { get; set; }

    public bool IsLate { get; set; }

    public string? ErrorCode { get; set; }

    public string? ErrorMessage { get; set; }

    public virtual LightingCommand Command { get; set; } = null!;

    public virtual DeviceMessage DeviceMessage { get; set; } = null!;
}

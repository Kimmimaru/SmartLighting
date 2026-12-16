using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class VwTelemetryDetail
{
    public long MessageId { get; set; }

    public Guid MessageUid { get; set; }

    public int ControllerId { get; set; }

    public int SensorId { get; set; }

    public long SensorAssignmentId { get; set; }

    public int LuminaireId { get; set; }

    public DateTime MeasuredAt { get; set; }

    public DateTime ReceivedAt { get; set; }

    public decimal? Value { get; set; }

    public string QualityStatus { get; set; } = null!;
}

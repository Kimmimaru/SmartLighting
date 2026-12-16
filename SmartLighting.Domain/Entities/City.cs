using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class City
{
    public int CityId { get; set; }

    public string Name { get; set; } = null!;

    public string Region { get; set; } = null!;

    public string CountryCode { get; set; } = null!;

    public string TimeZoneId { get; set; } = null!;

    public bool IsActive { get; set; }

    public virtual ICollection<Street> Streets { get; set; } = new List<Street>();

    public virtual ICollection<Zone> Zones { get; set; } = new List<Zone>();
}

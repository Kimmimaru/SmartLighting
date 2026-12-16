using System;
using System.Collections.Generic;

namespace SmartLighting.Domain.Entities;

public partial class Street
{
    public int StreetId { get; set; }

    public int CityId { get; set; }

    public string Name { get; set; } = null!;

    public bool IsActive { get; set; }

    public virtual City City { get; set; } = null!;

    public virtual ICollection<Zone> Zones { get; set; } = new List<Zone>();
}

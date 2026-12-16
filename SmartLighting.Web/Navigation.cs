using System.Security.Claims;

namespace SmartLighting.Web;

public sealed class Navigation(ClaimsPrincipal user)
{
    public bool Admin => user.IsInRole("Administrator");
    public bool Dispatcher => user.IsInRole("Dispatcher");
    public bool Technician => user.IsInRole("Technician");
    public bool Combined => new[] { Admin, Dispatcher, Technician }.Count(x => x) > 1;
    public string Cookie => "sl.section." + user.FindFirstValue(ClaimTypes.NameIdentifier);
    public string Roles => string.Join(", ", new[] { Admin ? "Адміністратор" : null,
        Dispatcher ? "Диспетчер" : null, Technician ? "Технік" : null }.Where(x => x != null));
    public bool Allows(string? section) => section switch
    {
        "Equipment" or "Operations" or "Events" => Admin || Dispatcher || Technician,
        "Employees" or "Territories" or "Audit" or "Cascade" => Admin,
        "Reports" => Dispatcher,
        "Tasks" or "Maintenance" => Technician,
        _ => false
    };
    public string? Start(string? last) => Combined && Allows(last) ? last :
        Admin ? "Equipment" : Dispatcher ? "Operations" : Technician ? "Tasks" : null;
}

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace SmartLighting.Web.Controllers;

[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class HelpController : Controller
{
    [HttpGet]
    public IActionResult Index()
    {
        var nav = new Navigation(User);
        var sections = new List<string> { "_Common" };
        if (nav.Admin) sections.Add("_Administrator");
        if (nav.Dispatcher) sections.Add("_Dispatcher");
        if (nav.Technician) sections.Add("_Technician");
        return View(sections);
    }
}

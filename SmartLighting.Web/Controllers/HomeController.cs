using Microsoft.AspNetCore.Mvc;

namespace SmartLighting.Web.Controllers;

public class HomeController : Controller
{
    public IActionResult Index()
    {
        var nav = new Navigation(User);
        var target = nav.Start(Request.Cookies[nav.Cookie]);
        return target == null ? Forbid() : RedirectToAction("Index", target);
    }

    public IActionResult Privacy()
    {
        return View();
    }

    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error() => StatusCode(500);
}

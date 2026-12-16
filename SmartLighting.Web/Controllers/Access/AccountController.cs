using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using SmartLighting.Infrastructure.Identity;
using SmartLighting.Web.Models;

namespace SmartLighting.Web.Controllers;

[Authorize]
public class AccountController : Controller
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly AuditService _audit;

    public AccountController(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        AuditService audit)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _audit = audit;
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return Url.IsLocalUrl(returnUrl) && !returnUrl!.StartsWith("/Account/Login", StringComparison.OrdinalIgnoreCase)
                ? LocalRedirect(returnUrl) : RedirectToAction("Index", "Home");
        }

        return View(new LoginViewModel
        {
            ReturnUrl = returnUrl
        });
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var user = await _userManager
            .FindByNameAsync(model.UserName.Trim());

        if (user is null || !user.IsActive)
        {
            await _audit.WriteAsync(
                null,
                null,
                "LoginFailed",
                user is null ? "Failure" : "Denied",
                "Employee",
                user?.Id.ToString(),
                reason: user is null
                    ? "Користувача не знайдено."
                    : "Обліковий запис деактивовано.");

            ModelState.AddModelError(
                string.Empty,
                "Неправильний логін або пароль.");

            return View(model);
        }

        var result = await _signInManager.PasswordSignInAsync(
            user,
            model.Password,
            model.RememberMe,
            lockoutOnFailure: true);

        if (result.Succeeded)
        {
            try
            {
                var roles = await _userManager.GetRolesAsync(user);

                await _audit.WriteAsync(
                    user.Id,
                    roles,
                    "Login",
                    "Success",
                    "Employee",
                    user.Id.ToString(),
                    newValues: new { user.FirstName, user.LastName });
            }
            catch
            {
                await _signInManager.SignOutAsync();
                throw;
            }

            if (Url.IsLocalUrl(model.ReturnUrl))
            {
                return LocalRedirect(model.ReturnUrl!);
            }

            return RedirectToAction("Index", "Home");
        }

        if (result.IsLockedOut)
        {
            await _audit.WriteAsync(
                null,
                null,
                "LoginLockedOut",
                "Denied",
                "Employee",
                user.Id.ToString(),
                reason: "Обліковий запис тимчасово заблоковано.");

            ModelState.AddModelError(
                string.Empty,
                "Обліковий запис тимчасово заблоковано. Спробуйте пізніше.");

            return View(model);
        }

        await _audit.WriteAsync(
            null,
            null,
            "LoginFailed",
            "Failure",
            "Employee",
            user.Id.ToString(),
            reason: "Автентифікацію не пройдено.");

        ModelState.AddModelError(
            string.Empty,
            "Неправильний логін або пароль.");

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        var userId = _userManager.GetUserId(User);

        try
        {
            await _audit.WriteForPrincipalAsync(
                User,
                "Logout",
                "Success",
                "Employee",
                userId);
        }
        finally
        {
            await _signInManager.SignOutAsync();
        }

        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult AccessDenied()
    {
        Response.StatusCode = 403;
        return View();
    }

    [HttpGet]
    [Authorize(Roles = "Administrator")]
    public IActionResult AdminCheck()
    {
        return Content("PASS — Administrator access granted.");
    }

    [HttpGet]
    [Authorize(Roles = "Technician")]
    public IActionResult TechnicianCheck()
    {
        return Content("PASS — Technician access granted.");
    }
}

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Infrastructure.Data;
using SmartLighting.Infrastructure.Identity;
using SmartLighting.Web.Models;

namespace SmartLighting.Web.Controllers;

[Authorize(Roles = "Administrator")]
public class EmployeesController : Controller
{
    private readonly UserManager<ApplicationUser> _userManager;

    private readonly SmartLightingIdentityDbContext _db;

    private readonly AuditService _audit;

    public EmployeesController(
        UserManager<ApplicationUser> userManager,
        SmartLightingIdentityDbContext db,
        AuditService audit)
    {
        _userManager = userManager;
        _db = db;
        _audit = audit;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var users = await _userManager.Users
            .AsNoTracking()
            .OrderBy(u => u.LastName)
            .ThenBy(u => u.FirstName)
            .ToListAsync();

        var employees = new List<EmployeeListItem>();

        foreach (var user in users)
        {
            employees.Add(new EmployeeListItem
            {
                Id = user.Id,
                UserName = user.UserName ?? "",
                FullName = $"{user.LastName} {user.FirstName} {user.MiddleName}".Trim(),
                Email = user.Email ?? "",
                IsActive = user.IsActive,
                Roles = await _userManager.GetRolesAsync(user)
            });
        }

        return View(employees);
    }

    [HttpGet]
    public IActionResult Create()
    {
        return View(new CreateEmployeeViewModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(
        CreateEmployeeViewModel model)
    {
        var roles = (model.Roles ?? new List<string>())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (roles.Count == 0)
        {
            ModelState.AddModelError(
                string.Empty,
                "Оберіть хоча б одну роль.");
        }

        if (roles.Any(role =>
            !CreateEmployeeViewModel.AvailableRoles.Contains(role)))
        {
            ModelState.AddModelError(
                string.Empty,
                "Обрано недопустиму роль.");
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        await using var transaction =
            await _db.Database.BeginTransactionAsync();

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = model.UserName.Trim(),
            FirstName = model.FirstName.Trim(),
            LastName = model.LastName.Trim(),
            MiddleName = model.MiddleName?.Trim(),
            Email = model.Email.Trim(),
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            LockoutEnabled = true
        };

        try
        {
            var result = await _userManager.CreateAsync(
                user, model.Password);

            if (!result.Succeeded)
            {
                AddIdentityErrors(result);
                await transaction.RollbackAsync();
                return View(model);
            }

            result = await _userManager.AddToRolesAsync(
                user, roles);

            if (!result.Succeeded)
            {
                AddIdentityErrors(result);
                await transaction.RollbackAsync();
                return View(model);
            }

            await _audit.WriteForPrincipalAsync(
                 User,
                "EmployeeCreated",
                "Success",
                "Employee",
                user.Id.ToString(),
                newValues: EmployeeSnapshot(user, roles));

            await transaction.CommitAsync();

            TempData["Success"] =
                "Працівника успішно створено.";

            return RedirectToAction(nameof(Index));
        }
        catch (Exception ex) when (
            ex is DbUpdateException ||
            ex is Microsoft.Data.SqlClient.SqlException)
        {
            await transaction.RollbackAsync();

            ModelState.AddModelError(
                string.Empty,
                "Не вдалося зберегти працівника. Перевірте унікальність даних.");

            return View(model);
        }
    }

    private static object EmployeeSnapshot(
    ApplicationUser user,
    IEnumerable<string> roles)
    {
        return new
        {
            user.Id,
            user.UserName,
            user.FirstName,
            user.LastName,
            user.MiddleName,
            user.Email,
            user.IsActive,
            Roles = roles.OrderBy(r => r).ToArray()
        };
    }

    private void AddIdentityErrors(IdentityResult result)
    {
        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(
                string.Empty, error.Description);
        }
    }

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id)
    {
        var user = await _userManager.FindByIdAsync(id.ToString());

        if (user is null)
            return NotFound();

        ViewData["Inactive"]=!user.IsActive;
        return View(new EditEmployeeViewModel
        {
            Id = user.Id,
            ConcurrencyStamp = user.ConcurrencyStamp ?? "",
            FirstName = user.FirstName,
            LastName = user.LastName,
            MiddleName = user.MiddleName,
            Email = user.Email ?? "",
            IsActive = user.IsActive,
            Roles = (await _userManager.GetRolesAsync(user)).ToList()
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(
        Guid id, EditEmployeeViewModel model)
    {
        if (id != model.Id)
            return BadRequest();

        model.Roles ??= new List<string>();

        var newRoles = model.Roles
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (newRoles.Count == 0)
        {
            ModelState.AddModelError(
                string.Empty,
                "Оберіть хоча б одну роль.");
        }

        if (newRoles.Any(role =>
            !CreateEmployeeViewModel.AvailableRoles.Contains(role)))
        {
            ModelState.AddModelError(
                string.Empty,
                "Обрано недопустиму роль.");
        }

        if (!ModelState.IsValid)
            return View(model);

        await using var transaction =
            await _db.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.Serializable);

        var user = await _userManager.FindByIdAsync(id.ToString());

        if (user is null)
            return NotFound();

        ViewData["Inactive"]=!user.IsActive;
        if (user.ConcurrencyStamp != model.ConcurrencyStamp)
        {
            ModelState.AddModelError(
                string.Empty,
                "Дані вже змінилися. Відкрийте форму повторно.");

            return View(model);
        }

        var oldRoles = await _userManager.GetRolesAsync(user);

        bool rolesChanged =
            !new HashSet<string>(oldRoles).SetEquals(newRoles);

        if (!Request.Form.ContainsKey(nameof(model.IsActive))) model.IsActive=user.IsActive;
        bool statusChanged = user.IsActive != model.IsActive;

        // Protection against changing one's own permissions
        if (_userManager.GetUserId(User) == user.Id.ToString()
            && (rolesChanged || statusChanged))
        {
            ModelState.AddModelError(
                string.Empty,
                "Не можна змінювати власні ролі або активність.");

            return View(model);
        }

        // Protection of the last active administrator
        if (user.IsActive &&
            oldRoles.Contains("Administrator") &&
            (!model.IsActive ||
             !newRoles.Contains("Administrator")))
        {
            var administrators = await _userManager
                .GetUsersInRoleAsync("Administrator");

            if (administrators.Count(u => u.IsActive) <= 1)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "Не можна деактивувати останнього адміністратора.");

                return View(model);
            }
        }

        var previous = EmployeeSnapshot(user, oldRoles);

        try
        {
            user.FirstName = model.FirstName.Trim();
            user.LastName = model.LastName.Trim();
            user.MiddleName = model.MiddleName?.Trim();

            if (user.Email != model.Email.Trim())
            {
                user.Email = model.Email.Trim();
                user.EmailConfirmed = false;
            }

            user.IsActive = model.IsActive;

            var result = await _userManager.UpdateAsync(user);

            if (!result.Succeeded)
            {
                AddIdentityErrors(result);
                return View(model);
            }

            var rolesToRemove = oldRoles.Except(newRoles).ToList();
            var rolesToAdd = newRoles.Except(oldRoles).ToList();

            if (rolesToRemove.Count > 0)
            {
                result = await _userManager.RemoveFromRolesAsync(
                    user, rolesToRemove);

                if (!result.Succeeded)
                {
                    AddIdentityErrors(result);
                    return View(model);
                }
            }

            if (rolesToAdd.Count > 0)
            {
                result = await _userManager.AddToRolesAsync(
                    user, rolesToAdd);

                if (!result.Succeeded)
                {
                    AddIdentityErrors(result);
                    return View(model);
                }
            }

            // Invalidate existing sessions
            if (rolesChanged || statusChanged)
            {
                result = await _userManager
                    .UpdateSecurityStampAsync(user);

                if (!result.Succeeded)
                {
                    AddIdentityErrors(result);
                    return View(model);
                }
            }

            

            var current = EmployeeSnapshot(user, newRoles);

            await _audit.WriteForPrincipalAsync(
                User,
                "EmployeeUpdated",
                "Success",
                "Employee",
                user.Id.ToString(),
                previousValues: previous,
                newValues: current);

            if (rolesChanged)
            {
                await _audit.WriteForPrincipalAsync(
                    User,
                    "RolesChanged",
                    "Success",
                    "Employee",
                    user.Id.ToString(),
                    previousValues: oldRoles.OrderBy(r => r).ToArray(),
                    newValues: newRoles.OrderBy(r => r).ToArray());
            }

            if (statusChanged)
            {
                await _audit.WriteForPrincipalAsync(
                    User,
                    user.IsActive
                        ? "EmployeeActivated"
                        : "EmployeeDeactivated",
                    "Success",
                    "Employee",
                    user.Id.ToString(),
                    previousValues: new
                    {
                        IsActive = !user.IsActive
                    },
                    newValues: new
                    {
                        IsActive = user.IsActive
                    });
            }

            await transaction.CommitAsync();

  
            TempData["Success"] =
                "Дані працівника успішно оновлено.";

            return RedirectToAction(nameof(Index));
        }
        catch (Exception ex) when (
            ex is DbUpdateException ||
            ex is Microsoft.Data.SqlClient.SqlException)
        {
            ModelState.AddModelError(
                string.Empty,
                "Не вдалося зберегти зміни. Перевірте дані.");

            return View(model);
        }
    }

}

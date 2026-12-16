using System.ComponentModel.DataAnnotations;

namespace SmartLighting.Web.Models;

public class EmployeeListItem
{
    public Guid Id { get; set; }
    public string UserName { get; set; } = "";
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public bool IsActive { get; set; }

    public IList<string> Roles { get; set; }
        = new List<string>();
}

public class CreateEmployeeViewModel
{
    [Required(ErrorMessage = "Введіть логін.")]
    [StringLength(256)]
    [Display(Name = "Логін")]
    public string UserName { get; set; } = "";

    [Required(ErrorMessage = "Введіть ім'я.")]
    [StringLength(100)]
    [Display(Name = "Ім'я")]
    public string FirstName { get; set; } = "";

    [Required(ErrorMessage = "Введіть прізвище.")]
    [StringLength(100)]
    [Display(Name = "Прізвище")]
    public string LastName { get; set; } = "";

    [StringLength(100)]
    [Display(Name = "По батькові")]
    public string? MiddleName { get; set; }

    [Required(ErrorMessage = "Введіть електронну пошту.")]
    [EmailAddress(ErrorMessage = "Некоректна електронна пошта.")]
    [StringLength(256)]
    [Display(Name = "Електронна пошта")]
    public string Email { get; set; } = "";

    [Required(ErrorMessage = "Введіть пароль.")]
    [StringLength(128, MinimumLength = 8)]
    [DataType(DataType.Password)]
    [Display(Name = "Пароль")]
    public string Password { get; set; } = "";

    public List<string> Roles { get; set; } = new();

    public static IReadOnlyList<string> AvailableRoles { get; }
        = Array.AsReadOnly(new[]
        {
            "Administrator",
            "Dispatcher",
            "Technician"
        });

}

public class EditEmployeeViewModel
{
    public Guid Id { get; set; }

    public string ConcurrencyStamp { get; set; } = "";

    [Required(ErrorMessage = "Введіть ім'я.")]
    [StringLength(100)]
    [Display(Name = "Ім'я")]
    public string FirstName { get; set; } = "";

    [Required(ErrorMessage = "Введіть прізвище.")]
    [StringLength(100)]
    [Display(Name = "Прізвище")]
    public string LastName { get; set; } = "";

    [StringLength(100)]
    [Display(Name = "По батькові")]
    public string? MiddleName { get; set; }

    [Required(ErrorMessage = "Введіть електронну пошту.")]
    [EmailAddress(ErrorMessage = "Некоректна електронна пошта.")]
    [StringLength(256)]
    [Display(Name = "Електронна пошта")]
    public string Email { get; set; } = "";

    [Display(Name = "Активний обліковий запис")]
    public bool IsActive { get; set; }

    public List<string> Roles { get; set; } = new();
}
using System.ComponentModel.DataAnnotations;

namespace SmartLighting.Web.Models;

public class LoginViewModel
{
    [Required(ErrorMessage = "Введіть логін.")]
    [Display(Name = "Логін")]
    public string UserName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Введіть пароль.")]
    [DataType(DataType.Password)]
    [Display(Name = "Пароль")]
    public string Password { get; set; } = string.Empty;

    [Display(Name = "Запам'ятати мене")]
    public bool RememberMe { get; set; }

    public string? ReturnUrl { get; set; }
}
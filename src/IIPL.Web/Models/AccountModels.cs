using System.ComponentModel.DataAnnotations;

namespace IIPL.Web.Models;

public sealed class LoginViewModel
{
    [Required, Display(Name = "Email or user name"), StringLength(256)]
    public string UserName { get; set; } = string.Empty;

    [Required, DataType(DataType.Password), StringLength(100)]
    public string Password { get; set; } = string.Empty;

    [Display(Name = "Keep me signed in on this device")]
    public bool RememberMe { get; set; }

    public string? ReturnUrl { get; set; }
}

public sealed class ChangePasswordViewModel
{
    [Required, DataType(DataType.Password), Display(Name = "Current password")]
    public string CurrentPassword { get; set; } = string.Empty;

    [Required, DataType(DataType.Password), Display(Name = "New password"), StringLength(100, MinimumLength = 8)]
    public string NewPassword { get; set; } = string.Empty;

    [Required, DataType(DataType.Password), Display(Name = "Confirm new password"), Compare(nameof(NewPassword), ErrorMessage = "The passwords do not match.")]
    public string ConfirmPassword { get; set; } = string.Empty;

    public bool IsForced { get; set; }
}

public sealed class ProfileViewModel
{
    public IIPL.Application.Employees.EmployeeDetailDto? Employee { get; set; }

    [Required, StringLength(60), Display(Name = "First name")]
    public string FirstName { get; set; } = string.Empty;

    [StringLength(60), Display(Name = "Last name")]
    public string? LastName { get; set; }

    [StringLength(20), Display(Name = "Mobile")]
    public string? Mobile { get; set; }

    [StringLength(150), Display(Name = "Emergency contact")]
    public string? EmergencyContact { get; set; }
}

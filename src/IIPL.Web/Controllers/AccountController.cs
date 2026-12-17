using IIPL.Application.Abstractions;
using IIPL.Application.Employees;
using IIPL.Infrastructure.Identity;
using IIPL.Web.Infrastructure;
using IIPL.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace IIPL.Web.Controllers;

public sealed class AccountController(
    SignInManager<ApplicationUser> signIn,
    UserManager<ApplicationUser> users,
    IAuditService audit,
    ICurrentUser currentUser,
    IEmployeeService employees,
    TimeProvider clock,
    ILogger<AccountController> logger) : Controller
{
    [AllowAnonymous, HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToAction("Index", "Home");
        }

        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [AllowAnonymous, HttpPost, EnableRateLimiting("login")]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var user = await users.FindByNameAsync(model.UserName.Trim()) ?? await users.FindByEmailAsync(model.UserName.Trim());
        if (user is null || !user.IsActive)
        {
            await audit.WriteAsync(user is null ? "Auth.LoginFailed" : "Auth.LoginBlocked", "User", user?.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                newValues: new { model.UserName, Channel = "Web" }, userId: user?.Id, userName: user?.UserName);
            ModelState.AddModelError(string.Empty, "Invalid email or password.");
            return View(model);
        }

        var result = await signIn.PasswordSignInAsync(user, model.Password, model.RememberMe, lockoutOnFailure: true);
        if (result.Succeeded)
        {
            user.LastLoginUtc = clock.GetUtcNow().UtcDateTime;
            await users.UpdateAsync(user);
            await audit.WriteAsync("Auth.LoginSucceeded", "User", user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                newValues: new { Channel = "Web" }, userId: user.Id, userName: user.UserName);
            logger.LogInformation("User {UserId} signed in", user.Id);
            return LocalRedirect(Url.IsLocalUrl(model.ReturnUrl) ? model.ReturnUrl! : "/");
        }

        await audit.WriteAsync(result.IsLockedOut ? "Auth.LockedOut" : "Auth.LoginFailed", "User", user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            newValues: new { Channel = "Web" }, userId: user.Id, userName: user.UserName);
        ModelState.AddModelError(string.Empty, result.IsLockedOut
            ? "Your account is locked for 15 minutes after repeated failed attempts."
            : "Invalid email or password.");
        return View(model);
    }

    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        await audit.WriteAsync("Auth.Logout", "User", currentUser.UserId?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await signIn.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    public IActionResult ChangePassword() =>
        View(new ChangePasswordViewModel { IsForced = User.HasClaim(CustomClaimTypes.MustChangePassword, "true") });

    [HttpPost]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model)
    {
        model.IsForced = User.HasClaim(CustomClaimTypes.MustChangePassword, "true");
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var user = await users.GetUserAsync(User);
        if (user is null)
        {
            return RedirectToAction(nameof(Login));
        }

        var result = await users.ChangePasswordAsync(user, model.CurrentPassword, model.NewPassword);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors)
            {
                ModelState.AddModelError(string.Empty, e.Description);
            }

            return View(model);
        }

        user.MustChangePassword = false;
        await users.UpdateAsync(user);
        await signIn.RefreshSignInAsync(user);
        await audit.WriteAsync("Auth.PasswordChanged", "User", user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        TempData["Success"] = "Your password has been changed.";
        return RedirectToAction("Index", "Home");
    }

    [HttpGet]
    public async Task<IActionResult> Profile()
    {
        if (currentUser.EmployeeId is not { } id)
        {
            return View(new ProfileViewModel());
        }

        var employee = await employees.GetAsync(id);
        return View(new ProfileViewModel
        {
            Employee = employee.IsSuccess ? employee.Value : null,
            FirstName = employee.IsSuccess ? employee.Value.FirstName : string.Empty,
            LastName = employee.IsSuccess ? employee.Value.LastName : null,
            Mobile = employee.IsSuccess ? employee.Value.Mobile : null,
            EmergencyContact = employee.IsSuccess ? employee.Value.EmergencyContact : null,
        });
    }

    [HttpPost]
    public async Task<IActionResult> Profile(ProfileViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return await Profile();
        }

        var nameResult = await employees.UpdateMyNameAsync(model.FirstName, model.LastName);
        if (nameResult.IsFailure)
        {
            ModelState.AddErrors(nameResult.Error);
            return await Profile();
        }

        var result = await employees.UpdateMyContactAsync(model.Mobile, model.EmergencyContact);
        if (result.IsFailure)
        {
            ModelState.AddErrors(result.Error);
            return await Profile();
        }

        // Re-issue the sign-in cookie so the new name shows in the header straight away.
        if (await users.GetUserAsync(User) is { } me)
        {
            await signIn.RefreshSignInAsync(me);
        }

        TempData["Success"] = "Profile updated.";
        return RedirectToAction(nameof(Profile));
    }

    [AllowAnonymous, HttpGet]
    public IActionResult AccessDenied() => View();
}

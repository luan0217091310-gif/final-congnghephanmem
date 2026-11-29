using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SaigonBite.Core.Domain;
using SaigonBite.Data.Services;
using SaigonBite.Web.Authentication;
using SaigonBite.Web.Localization;
using SaigonBite.Web.Models;

namespace SaigonBite.Web.Controllers;

public sealed class AccountController(AccountService accounts, IConfiguration configuration, ITextProvider text)
    : AppController(text)
{
    private const string PendingId = "RegistrationId";
    private const string PendingRole = "RegistrationRole";
    private const string PendingCode = "RegistrationCode";
    private bool Demo => configuration.GetValue<bool>("Database:SeedDemoData");
    private int CurrentId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public IActionResult Login(string? returnUrl) => View(new LoginViewModel { ReturnUrl = returnUrl, Demo = Demo });

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model, CancellationToken ct)
    {
        var account = ModelState.IsValid
            ? await accounts.SignInAsync(model.UserName, model.Password, model.AccountType, Demo, ct) : null;
        if (account is null)
        {
            ModelState.AddModelError("", Text["Error.LoginFailed"]);
            ModelState.Remove(nameof(model.Password));
            model.Password = null;
            model.Demo = Demo;
            return View(model);
        }
        await SignInAsync(account);
        return !string.IsNullOrEmpty(model.ReturnUrl) && Url.IsLocalUrl(model.ReturnUrl)
            ? LocalRedirect(model.ReturnUrl)
            : RedirectToAction("Index", "Home");
    }

    [HttpGet]
    public IActionResult Register(UserRole role = UserRole.LocalCustomer) =>
        role.IsCustomer() ? View(new AccountForm { Role = role }) : BadRequest();

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(AccountForm model, CancellationToken ct)
    {
        if (!model.Role.IsCustomer()) return BadRequest();
        if (ModelState.IsValid)
        {
            var start = await accounts.StartRegistrationAsync(model.ToInput(), ct);
            if (start.Success)
            {
                var pending = start.Value!;
                TempData[PendingId] = pending.ChallengeId;
                TempData[PendingRole] = pending.Role.ToString();
                TempData[PendingCode] = pending.SimulatedCode;
                return RedirectToAction(nameof(Verify));
            }
            AddErrors(start.Errors);
        }
        model.Password = null;
        return View(model);
    }

    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult Verify() =>
        TempData.Peek(PendingId) is Guid ? View(VerificationView()) : RedirectToAction(nameof(Register));

    [HttpPost, ValidateAntiForgeryToken]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Verify(VerificationForm model, CancellationToken ct)
    {
        if (TempData.Peek(PendingId) is not Guid id) return RedirectToAction(nameof(Register));
        var result = await accounts.VerifyRegistrationAsync(id, model.Code?.Trim(), ct);
        if (result.Success)
        {
            TempData.Remove(PendingId);
            TempData.Remove(PendingRole);
            TempData.Remove(PendingCode);
            await SignInAsync(result.Value!);
            Flash("Accounts.Registered");
            return RedirectToAction("Index", "Menu");
        }
        AddErrors(result.Errors);
        return View(VerificationView());
    }

    [Authorize, HttpGet]
    public async Task<IActionResult> Profile(CancellationToken ct)
    {
        var profile = await accounts.FindAsync(CurrentId, ct);
        return profile is { Active: true } ? View(AccountForm.From(profile)) : Forbid();
    }

    [Authorize, HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Profile(AccountForm model, CancellationToken ct)
    {
        var profile = await accounts.FindAsync(CurrentId, ct);
        if (profile is not { Active: true }) return Forbid();
        if (ModelState.IsValid)
        {
            var result = await accounts.UpdateProfileAsync(CurrentId,
                profile.Role.IsCustomer() ? model.DisplayName : profile.Name, model.Nationality,
                model.Hotel, model.Room, DecodeVersion(model.RowVersion), ct);
            if (result.Success || result.Conflict)
            {
                Flash(result.Success ? "Msg.Updated" : "Msg.StaleEdit", result.Success ? "success" : "warning");
                return RedirectToAction(nameof(Profile));
            }
            AddErrors(result.Errors);
        }
        model.Role = profile.Role;
        model.Phone = profile.Phone;
        model.Passport = profile.Passport;
        model.Email = profile.Email;
        return View(model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        Flash("Msg.LoggedOut", "info");
        return RedirectToAction("Index", "Home");
    }

    public IActionResult Denied()
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return View();
    }

    private VerificationForm VerificationView() => new()
    {
        SimulatedCode = TempData.Peek(PendingCode) as string,
        Tourist = (TempData.Peek(PendingRole) as string) == nameof(UserRole.ForeignTourist)
    };

    private Task SignInAsync(AccountIdentity account) =>
        HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, AccountCookie.Principal(account));
}

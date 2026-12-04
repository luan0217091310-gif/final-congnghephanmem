using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SaigonBite.Core.Domain;
using SaigonBite.Data.Email;
using SaigonBite.Data.Services;
using SaigonBite.Web.Authentication;
using SaigonBite.Web.Localization;
using SaigonBite.Web.Models;
using SaigonBite.Web.Notifications;

namespace SaigonBite.Web.Controllers;

public sealed class AccountController(AccountService accounts, IConfiguration configuration, ITextProvider text,
    IEmailSender email, ILogger<AccountController> logger)
    : AppController(text)
{
    private const string PendingId = "RegistrationId";
    private const string PendingRole = "RegistrationRole";
    private const string PendingCode = "RegistrationCode";
    private const string PendingSentTo = "RegistrationSentTo";
    private const string PendingEmailFailed = "RegistrationEmailFailed";
    private const string ResetId = "ResetId";
    private const string ResetTourist = "ResetTourist";
    private const string ResetCode = "ResetCode";
    private const string ResetEmailFailed = "ResetEmailFailed";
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
                TempData.Remove(PendingSentTo);
                TempData.Remove(PendingEmailFailed);
                var code = pending.SimulatedCode;
                // A tourist verifies the email address by a code sent to it. Without SMTP, or for a reserved demo domain,
                // the simulated code of the Specification is shown instead; a local customer always gets the simulated SMS.
                if (pending.Role == UserRole.ForeignTourist && email.Enabled && EmailAddresses.IsDeliverable(model.Email))
                {
                    var address = model.Email!.Trim();
                    if (await TrySendAsync(CodeEmails.Purpose.Registration, code, address, ct))
                    {
                        TempData[PendingSentTo] = EmailAddresses.Mask(address);
                        code = null;
                    }
                    else TempData[PendingEmailFailed] = true;
                }
                if (code is null) TempData.Remove(PendingCode);
                else TempData[PendingCode] = code;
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
            TempData.Remove(PendingSentTo);
            TempData.Remove(PendingEmailFailed);
            await SignInAsync(result.Value!);
            Flash("Accounts.Registered");
            return RedirectToAction("Index", "Menu");
        }
        AddErrors(result.Errors);
        return View(VerificationView());
    }

    [HttpGet]
    public IActionResult ForgotPassword() => View(new ForgotPasswordForm());

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordForm model, CancellationToken ct)
    {
        if (model.AccountType is not (AccountSignIn.Local or AccountSignIn.Tourist))
            ModelState.AddModelError(nameof(model.AccountType), Text["Accounts.Error.Role"]);
        if (string.IsNullOrWhiteSpace(model.Login) || model.Login.Length > 254)
            ModelState.AddModelError(nameof(model.Login), Text["Reset.Error.Login"]);
        if (!ModelState.IsValid) return View(model);

        var tourist = model.AccountType == AccountSignIn.Tourist;
        var start = await accounts.StartPasswordResetAsync(model.AccountType!.Value, model.Login, ct);
        if (start.Throttled)
        {
            ModelState.AddModelError("", Text["Reset.Error.Throttled"]);
            return View(model);
        }

        TempData[ResetId] = start.ChallengeId;
        TempData[ResetTourist] = tourist;
        TempData.Remove(ResetCode);
        TempData.Remove(ResetEmailFailed);
        if (!tourist || !email.Enabled)
            TempData[ResetCode] = start.Code;                       // simulated SMS, or no SMTP: the Specification's simulated code
        else if (start.Email is { } address)
        {
            if (!EmailAddresses.IsDeliverable(address))
                TempData[ResetCode] = start.Code;                   // seeded demo address on a reserved domain
            else if (!await TrySendAsync(CodeEmails.Purpose.PasswordReset, start.Code, address, ct))
            {
                TempData[ResetCode] = start.Code;
                TempData[ResetEmailFailed] = true;
            }
        }
        // An unknown tourist gets the same "if the details match" page and no code, so the page does not reveal accounts.
        return RedirectToAction(nameof(ResetPassword));
    }

    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult ResetPassword() =>
        TempData.Peek(ResetId) is Guid ? View(ResetView(new ResetPasswordForm())) : RedirectToAction(nameof(ForgotPassword));

    [HttpPost, ValidateAntiForgeryToken]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> ResetPassword(ResetPasswordForm model, CancellationToken ct)
    {
        if (TempData.Peek(ResetId) is not Guid id) return RedirectToAction(nameof(ForgotPassword));
        if (model.Password != model.ConfirmPassword)
            ModelState.AddModelError(nameof(model.ConfirmPassword), Text["Reset.Error.Mismatch"]);
        else
        {
            var result = await accounts.ResetPasswordAsync(id, model.Code?.Trim(), model.Password, ct);
            if (result.Success)
            {
                TempData.Remove(ResetId);
                TempData.Remove(ResetTourist);
                TempData.Remove(ResetCode);
                TempData.Remove(ResetEmailFailed);
                Flash("Reset.Done");
                return RedirectToAction(nameof(Login));
            }
            if (result.Conflict) ModelState.AddModelError("", Text["Msg.StaleEdit"]);
            AddErrors(result.Errors);
        }
        model.Password = model.ConfirmPassword = null;
        return View(ResetView(model));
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
        Tourist = (TempData.Peek(PendingRole) as string) == nameof(UserRole.ForeignTourist),
        SentTo = TempData.Peek(PendingSentTo) as string,
        EmailFailed = TempData.Peek(PendingEmailFailed) is true
    };

    private ResetPasswordForm ResetView(ResetPasswordForm model)
    {
        model.SimulatedCode = TempData.Peek(ResetCode) as string;
        model.Tourist = TempData.Peek(ResetTourist) is true;
        model.EmailFailed = TempData.Peek(ResetEmailFailed) is true;
        return model;
    }

    /// <summary>Sends a code email. A failure is logged and reported to the caller, which then shows the simulated code.</summary>
    private async Task<bool> TrySendAsync(CodeEmails.Purpose purpose, string code, string address, CancellationToken ct)
    {
        try
        {
            await email.SendAsync(CodeEmails.Build(Text, purpose, code, address), ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The {Purpose} code email could not be sent.", purpose);
            return false;
        }
    }

    private Task SignInAsync(AccountIdentity account) =>
        HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, AccountCookie.Principal(account));
}

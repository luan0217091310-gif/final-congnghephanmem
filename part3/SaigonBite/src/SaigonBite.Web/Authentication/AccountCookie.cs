using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using SaigonBite.Data.Services;

namespace SaigonBite.Web.Authentication;

public sealed class AccountCookie(AccountService accounts) : CookieAuthenticationEvents
{
    private const string SessionClaim = "sb_session";

    public static ClaimsPrincipal Principal(AccountIdentity account) =>
        new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, account.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new Claim(ClaimTypes.Name, account.Name),
            new Claim(ClaimTypes.Role, account.Role.ToString()),
            new Claim(SessionClaim, account.SessionVersion.ToString("D"))
        ], CookieAuthenticationDefaults.AuthenticationScheme));

    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        var account = int.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) &&
            Guid.TryParse(principal.FindFirstValue(SessionClaim), out var version)
            ? await accounts.SessionAsync(id, version, context.HttpContext.RequestAborted) : null;
        if (account is null)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }
        if (principal!.Identity?.Name != account.Name || !principal.IsInRole(account.Role.ToString()))
        {
            context.ReplacePrincipal(Principal(account));
            context.ShouldRenew = true;
        }
    }
}

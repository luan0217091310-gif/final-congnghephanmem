using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Data.Services;

namespace SaigonBite.Tests;

/// <summary>Forgot password (FR3 extension): customer identity, code checks, expiry, resend delay and session revocation.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class PasswordResetTests(LocalDbFixture fixture)
{
    private const string OldPassword = "Original#2026";
    private const string NewPassword = "Changed#2026";

    [Fact(DisplayName = "T-245 FR3 NFR4 a local customer resets the password with the code, which works once and ends old sessions")]
    public async Task LocalCustomerResetsPassword()
    {
        await using var db = fixture.CreateContext();
        var clock = new MutableClock();
        var accounts = new AccountService(db, clock);
        var phone = UniquePhone();
        var account = await RegisterLocalAsync(accounts, phone);

        var start = await accounts.StartPasswordResetAsync(AccountSignIn.Local, $"  {phone} ");
        Assert.False(start.Throttled);
        Assert.Null(start.Email);
        var stored = await db.PasswordResetChallenges.AsNoTracking().SingleAsync(c => c.ChallengeId == start.ChallengeId);
        Assert.Equal(account.Id, stored.UserId);
        Assert.DoesNotContain(start.Code, stored.CodeHash);

        var wrong = start.Code == "000000" ? "111111" : "000000";
        Assert.Equal("Accounts.Error.Code", (await accounts.ResetPasswordAsync(start.ChallengeId, wrong, NewPassword)).Errors["Code"]);
        Assert.True((await accounts.ResetPasswordAsync(start.ChallengeId, start.Code, NewPassword)).Success);

        Assert.Null(await accounts.SignInAsync(phone, OldPassword, AccountSignIn.Local, false));
        Assert.NotNull(await accounts.SignInAsync(phone, NewPassword, AccountSignIn.Local, false));
        Assert.Null(await accounts.SessionAsync(account.Id, account.SessionVersion));
        Assert.False(await db.PasswordResetChallenges.AnyAsync(c => c.UserId == account.Id));
        Assert.Equal("Accounts.Error.Expired",
            (await accounts.ResetPasswordAsync(start.ChallengeId, start.Code, "Another#2026")).Errors[""]);
    }

    [Fact(DisplayName = "T-246 FR3 BR18 a tourist is found by passport or email; unknown, staff and shared-email requests store nothing")]
    public async Task TouristIdentityAndUnknownAccounts()
    {
        await using var db = fixture.CreateContext();
        var clock = new MutableClock();
        var accounts = new AccountService(db, clock);
        var passport = UniquePassport();
        var email = $"reset-{Guid.NewGuid():N}@mail.test";
        var tourist = await RegisterTouristAsync(accounts, passport, email);

        var byEmail = await accounts.StartPasswordResetAsync(AccountSignIn.Tourist, email.ToUpperInvariant());
        Assert.Equal(email, byEmail.Email);
        clock.Now += AccountService.ResetResendDelay + TimeSpan.FromSeconds(1);
        var byPassport = await accounts.StartPasswordResetAsync(AccountSignIn.Tourist, passport.ToLowerInvariant());
        Assert.Equal(email, byPassport.Email);
        // a new code replaces the previous one
        Assert.False(await db.PasswordResetChallenges.AnyAsync(c => c.ChallengeId == byEmail.ChallengeId));
        Assert.Equal(tourist.Id, (await db.PasswordResetChallenges.AsNoTracking().SingleAsync(c => c.ChallengeId == byPassport.ChallengeId)).UserId);

        // the wrong account type, an unknown identifier and staff accounts get a challenge id that matches no row
        foreach (var (type, login) in new[]
                 {
                     (AccountSignIn.Local, passport), (AccountSignIn.Tourist, UniquePassport()),
                     (AccountSignIn.Tourist, "nobody@mail.test"), (AccountSignIn.Staff, "admin"), (AccountSignIn.Local, "")
                 })
        {
            var start = await accounts.StartPasswordResetAsync(type, login);
            Assert.False(start.Throttled);
            Assert.Null(start.Email);
            Assert.Equal(6, start.Code.Length);
            Assert.False(await db.PasswordResetChallenges.AnyAsync(c => c.ChallengeId == start.ChallengeId));
            Assert.Equal("Accounts.Error.Expired", (await accounts.ResetPasswordAsync(start.ChallengeId, start.Code, NewPassword)).Errors[""]);
        }

        // an email used by two tourist accounts identifies neither of them
        await RegisterTouristAsync(accounts, UniquePassport(), email);
        clock.Now += AccountService.ResetResendDelay + TimeSpan.FromSeconds(1);
        var shared = await accounts.StartPasswordResetAsync(AccountSignIn.Tourist, email);
        Assert.Null(shared.Email);
        Assert.False(await db.PasswordResetChallenges.AnyAsync(c => c.ChallengeId == shared.ChallengeId));
    }

    [Fact(DisplayName = "T-247 FR3 a second code within one minute is refused; after the delay a new code is issued")]
    public async Task ResendDelay()
    {
        await using var db = fixture.CreateContext();
        var clock = new MutableClock();
        var accounts = new AccountService(db, clock);
        var phone = UniquePhone();
        await RegisterLocalAsync(accounts, phone);

        var first = await accounts.StartPasswordResetAsync(AccountSignIn.Local, phone);
        clock.Now += TimeSpan.FromSeconds(59);
        var throttled = await accounts.StartPasswordResetAsync(AccountSignIn.Local, phone);
        Assert.True(throttled.Throttled);
        Assert.True(await db.PasswordResetChallenges.AnyAsync(c => c.ChallengeId == first.ChallengeId));

        clock.Now += TimeSpan.FromSeconds(2);
        var second = await accounts.StartPasswordResetAsync(AccountSignIn.Local, phone);
        Assert.False(second.Throttled);
        Assert.Equal("Accounts.Error.Expired", (await accounts.ResetPasswordAsync(first.ChallengeId, first.Code, NewPassword)).Errors[""]);
        Assert.True((await accounts.ResetPasswordAsync(second.ChallengeId, second.Code, NewPassword)).Success);
    }

    [Fact(DisplayName = "T-248 FR3 BR18 the new password follows the policy; five wrong codes or ten minutes end the code (BVA 7/8 characters)")]
    public async Task PolicyAttemptsAndExpiry()
    {
        await using var db = fixture.CreateContext();
        var clock = new MutableClock();
        var accounts = new AccountService(db, clock);
        var phone = UniquePhone();
        await RegisterLocalAsync(accounts, phone);

        var start = await accounts.StartPasswordResetAsync(AccountSignIn.Local, phone);
        // a weak password is refused before the code is checked, so it does not use up an attempt
        Assert.Equal("Accounts.Error.Password", (await accounts.ResetPasswordAsync(start.ChallengeId, start.Code, "Seven#7")).Errors["Password"]);
        Assert.Equal(AccountService.ResetAttempts,
            (await db.PasswordResetChallenges.AsNoTracking().SingleAsync(c => c.ChallengeId == start.ChallengeId)).AttemptsRemaining);

        var wrong = start.Code == "000000" ? "111111" : "000000";
        for (var attempt = 1; attempt < AccountService.ResetAttempts; attempt++)
            Assert.Equal("Accounts.Error.Code", (await accounts.ResetPasswordAsync(start.ChallengeId, wrong, NewPassword)).Errors["Code"]);
        Assert.Equal("Accounts.Error.Expired", (await accounts.ResetPasswordAsync(start.ChallengeId, wrong, NewPassword)).Errors["Code"]);
        Assert.Equal("Accounts.Error.Expired", (await accounts.ResetPasswordAsync(start.ChallengeId, start.Code, NewPassword)).Errors[""]);

        clock.Now += AccountService.ResetResendDelay + TimeSpan.FromSeconds(1);
        var timed = await accounts.StartPasswordResetAsync(AccountSignIn.Local, phone);
        clock.Now += AccountService.ResetLifetime;
        Assert.Equal("Accounts.Error.Expired", (await accounts.ResetPasswordAsync(timed.ChallengeId, timed.Code, "Eight#88")).Errors[""]);

        clock.Now += AccountService.ResetResendDelay;
        var last = await accounts.StartPasswordResetAsync(AccountSignIn.Local, phone);
        Assert.True((await accounts.ResetPasswordAsync(last.ChallengeId, last.Code, "Eight#88")).Success);
        Assert.NotNull(await accounts.SignInAsync(phone, "Eight#88", AccountSignIn.Local, false));
    }

    private static async Task<AccountIdentity> RegisterLocalAsync(AccountService accounts, string phone)
    {
        var start = (await accounts.StartRegistrationAsync(new AccountInput("Reset local", OldPassword, UserRole.LocalCustomer,
            phone, null, null, null, null, null, null))).Value!;
        return (await accounts.VerifyRegistrationAsync(start.ChallengeId, start.SimulatedCode)).Value!;
    }

    private static async Task<AccountIdentity> RegisterTouristAsync(AccountService accounts, string passport, string email)
    {
        var start = (await accounts.StartRegistrationAsync(new AccountInput("Reset tourist", OldPassword, UserRole.ForeignTourist,
            null, passport, "Japan", email, null, null, null))).Value!;
        return (await accounts.VerifyRegistrationAsync(start.ChallengeId, start.SimulatedCode)).Value!;
    }

    internal static string UniquePhone() => "09" + Random.Shared.Next(0, 100_000_000).ToString("D8");

    internal static string UniquePassport() => "R" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant();

    internal sealed class MutableClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}

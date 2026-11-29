using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Security;
using SaigonBite.Data.Services;

namespace SaigonBite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class AccountServiceTests(LocalDbFixture fixture)
{
    private const string Password = "Practice#924";

    [Theory(DisplayName = "T-48 FR1 Vietnamese mobile numbers use accepted prefixes and ten ASCII digits")]
    [InlineData("0123456789")]
    [InlineData("093456789")]
    [InlineData("09934567890")]
    [InlineData("09１２３４５６７８")]
    public async Task RejectsInvalidMobile(string phone)
    {
        await using var db = fixture.CreateContext();
        var result = await new AccountService(db, TimeProvider.System).StartRegistrationAsync(Local(phone));
        Assert.Equal("Accounts.Error.Phone", result.Errors["Phone"]);
    }

    [Theory(DisplayName = "T-49 FR2 tourist identity requires an ASCII passport of six to nine characters")]
    [InlineData("P1234")]
    [InlineData("P123456789")]
    [InlineData("PB#1234")]
    [InlineData("PBá1234")]
    public async Task RejectsInvalidPassport(string passport)
    {
        await using var db = fixture.CreateContext();
        var result = await new AccountService(db, TimeProvider.System).StartRegistrationAsync(Tourist(passport));
        Assert.Equal("Accounts.Error.Passport", result.Errors["Passport"]);
    }

    [Fact(DisplayName = "T-212 FR1 FR4 NFR4 local account requires a valid OTP before login and stores a salted hash")]
    public async Task RegistersVerifiedLocalExactlyOnce()
    {
        await using var db = fixture.CreateContext();
        var accounts = new AccountService(db, TimeProvider.System);
        var phone = "0398601212";
        var input = Local(phone);
        var created = await accounts.StartRegistrationAsync(input);
        Assert.True(created.Success);
        var pending = created.Value!;
        Assert.Null(await accounts.SignInAsync(phone, Password, AccountSignIn.Local, false));
        Assert.DoesNotContain(Password, (await db.RegistrationChallenges.FindAsync(pending.ChallengeId))!.DraftJson);
        var wrong = pending.SimulatedCode == "123456" ? "654321" : "123456";
        Assert.Equal("Accounts.Error.Code", (await accounts.VerifyRegistrationAsync(pending.ChallengeId, wrong)).Errors["Code"]);
        var verified = await accounts.VerifyRegistrationAsync(pending.ChallengeId, pending.SimulatedCode);
        Assert.True(verified.Success);
        var account = Assert.IsType<AccountIdentity>(await accounts.SignInAsync(phone, Password, AccountSignIn.Local, false));
        Assert.Equal(verified.Value!.Id, account.Id);
        Assert.Null(await accounts.SignInAsync(phone, "different password", AccountSignIn.Local, false));
        Assert.False((await accounts.VerifyRegistrationAsync(pending.ChallengeId, pending.SimulatedCode)).Success);
        Assert.Equal("Accounts.Error.Duplicate", (await accounts.StartRegistrationAsync(input)).Errors["Phone"]);
        var user = await db.Users.AsNoTracking().Include(row => row.LocalProfile).SingleAsync(row => row.UserId == account.Id);
        Assert.True(user.LocalProfile!.OtpVerified);
        Assert.True(PasswordHasher.Verify(Password, user.PasswordHash));
        Assert.DoesNotContain(Password, user.PasswordHash);
        Assert.Null(await accounts.SignInAsync(input.DisplayName, Password, AccountSignIn.Local, false));
    }

    [Fact(DisplayName = "T-213 FR2 FR3 tourist registration verifies email code and profile changes preserve the identity")]
    public async Task RegistersTouristAndUpdatesAllowedProfileFields()
    {
        await using var db = fixture.CreateContext();
        var accounts = new AccountService(db, TimeProvider.System);
        var input = Tourist("a9b0123");
        Assert.Equal("Accounts.Error.Email", (await accounts.StartRegistrationAsync(input with { Email = "invalid@" })).Errors["Email"]);
        Assert.Equal("Accounts.Error.Nationality", (await accounts.StartRegistrationAsync(input with { Nationality = null })).Errors["Nationality"]);
        Assert.Equal("Accounts.Error.Password", (await accounts.StartRegistrationAsync(input with { Password = "1234567" })).Errors["Password"]);
        var started = (await accounts.StartRegistrationAsync(input)).Value!;
        var result = await accounts.VerifyRegistrationAsync(started.ChallengeId, started.SimulatedCode);
        Assert.True(result.Success);
        var id = result.Value!.Id;
        var initial = (await accounts.FindAsync(id))!;
        Assert.Equal("A9B0123", initial.Passport);
        Assert.Equal("Hotel Test", initial.Hotel);
        Assert.Equal("402", initial.Room);
        Assert.Null(await accounts.SignInAsync(input.Passport, Password, AccountSignIn.Local, false));
        Assert.NotNull(await accounts.SignInAsync(input.Passport, Password, AccountSignIn.Tourist, false));
        Assert.True((await accounts.UpdateProfileAsync(id, "Edited traveler", "Singapore", "New Hotel", "403", initial.RowVersion)).Success);
        Assert.True((await accounts.UpdateProfileAsync(id, "Old tab", "Japan", "", "", initial.RowVersion)).Conflict);
        var saved = (await accounts.FindAsync(id))!;
        Assert.Equal("Edited traveler", saved.Name);
        Assert.Equal("New Hotel", saved.Hotel);
        Assert.Equal("403", saved.Room);
        Assert.Equal(initial.Passport, saved.Passport);
        Assert.Equal(initial.Email, saved.Email);
        Assert.Equal(UserRole.ForeignTourist, saved.Role);
    }

    [Fact(DisplayName = "T-214 FR1 FR2 verification expires and stops accepting codes after five errors")]
    public async Task VerificationEnforcesExpiryAndAttemptLimit()
    {
        await using var db = fixture.CreateContext();
        var clock = new MutableClock();
        var accounts = new AccountService(db, clock);
        var expired = (await accounts.StartRegistrationAsync(Local("0398601214"))).Value!;
        clock.Now = clock.Now.AddMinutes(10);
        Assert.Equal("Accounts.Error.Expired",
            (await accounts.VerifyRegistrationAsync(expired.ChallengeId, expired.SimulatedCode)).Errors[""]);
        var locked = (await accounts.StartRegistrationAsync(Tourist("P1214A"))).Value!;
        var wrong = locked.SimulatedCode == "123456" ? "654321" : "123456";
        for (var attempt = 0; attempt < 5; attempt++)
            Assert.False((await accounts.VerifyRegistrationAsync(locked.ChallengeId, wrong)).Success);
        Assert.Equal("Accounts.Error.Expired",
            (await accounts.VerifyRegistrationAsync(locked.ChallengeId, locked.SimulatedCode)).Errors[""]);
    }

    [Fact(DisplayName = "T-215 FR3 FR4 FR34 NFR4 staff administration preserves historical data and revokes sessions")]
    public async Task ManagesKitchenAccountAndInvalidatesOldCookies()
    {
        var world = await DbWorld.CreateAsync(fixture);
        await using var db = fixture.CreateContext();
        var accounts = new AccountService(db, TimeProvider.System);
        var staff = new AccountInput("Kitchen " + Guid.NewGuid().ToString("N"), Password, UserRole.KitchenStaff,
            null, null, null, null, null, null, world.HubId);
        Assert.Equal("Accounts.Error.Hub", (await accounts.AdminCreateAsync(staff with { HubId = null })).Errors["HubId"]);
        Assert.True((await accounts.AdminCreateAsync(staff)).Success);
        Assert.Equal("Accounts.Error.Duplicate", (await accounts.AdminCreateAsync(staff)).Errors["DisplayName"]);
        var signedIn = (await accounts.SignInAsync(staff.DisplayName, Password, AccountSignIn.Staff, false))!;
        var initial = (await accounts.FindAsync(signedIn.Id))!;
        Assert.Contains(await accounts.ListAsync(), row => row.Id == signedIn.Id && row.Name == staff.DisplayName);
        Assert.Equal(world.HubId, initial.HubId);
        Assert.True((await accounts.AdminEditAsync(initial.Id, staff with { Role = UserRole.Admin, HubId = world.OtherHubId,
            Password = null }, initial.RowVersion)).Success);
        var edited = (await accounts.FindAsync(initial.Id))!;
        Assert.Equal(UserRole.KitchenStaff, edited.Role);
        Assert.Equal(world.OtherHubId, edited.HubId);
        Assert.Null(await accounts.SessionAsync(initial.Id, signedIn.SessionVersion));
        var newSession = (await accounts.SignInAsync(staff.DisplayName, Password, AccountSignIn.Staff, false))!;
        Assert.True((await accounts.SetActiveAsync(world.AdminId, edited.Id, false, edited.RowVersion)).Success);
        Assert.Null(await accounts.SessionAsync(edited.Id, newSession.SessionVersion));
        Assert.Null(await accounts.SignInAsync(staff.DisplayName, Password, AccountSignIn.Staff, false));
        var inactive = (await accounts.FindAsync(edited.Id))!;
        Assert.False(inactive.Active);
        Assert.Equal(world.OtherHubId, inactive.HubId);
        Assert.True((await accounts.SetActiveAsync(world.AdminId, inactive.Id, true, inactive.RowVersion)).Success);
        Assert.Null(await accounts.SessionAsync(edited.Id, newSession.SessionVersion));
        Assert.NotNull(await accounts.SignInAsync(staff.DisplayName, Password, AccountSignIn.Staff, false));
    }

    [Fact(DisplayName = "T-237 FR1 FR2 FR4 duplicate customer display names do not lock staff or customers out of sign-in")]
    public async Task DisplayNameCollisionsKeepEveryAccountReachable()
    {
        await using var db = fixture.CreateContext();
        var accounts = new AccountService(db, TimeProvider.System);
        var staffName = "T237 Admin " + Guid.NewGuid().ToString("N")[..8];
        var localName = "T237 Local " + Guid.NewGuid().ToString("N")[..8];
        Assert.True((await accounts.AdminCreateAsync(new AccountInput(staffName, Password, UserRole.Admin,
            null, null, null, null, null, null, null))).Success);
        var staff = (await accounts.SignInAsync(staffName, Password, AccountSignIn.Staff, false))!;
        var first = await RegisterAsync(accounts, Local("0398702371") with { DisplayName = localName });
        var namedAsStaff = await RegisterAsync(accounts, Local("0398702372") with { DisplayName = staffName });
        var namedAsPhone = await RegisterAsync(accounts, Local("0398702373") with { DisplayName = "0398702371" });
        var sameName = await RegisterAsync(accounts, Local("0398702374") with { DisplayName = localName });
        var tourist = await RegisterAsync(accounts, Tourist("T237P01"));
        await RegisterAsync(accounts, Local("0398702375") with { DisplayName = "T237P01" });

        foreach (var demo in new[] { true, false })
        {
            Assert.Equal(staff.Id, (await accounts.SignInAsync(staffName, Password, null, demo))?.Id);
            Assert.Equal(staff.Id, (await accounts.SignInAsync(staffName, Password, AccountSignIn.Staff, demo))?.Id);
            Assert.Equal(first, (await accounts.SignInAsync("0398702371", Password, null, demo))?.Id);
            Assert.Equal(first, (await accounts.SignInAsync("0398702371", Password, AccountSignIn.Local, demo))?.Id);
            Assert.Equal(tourist, (await accounts.SignInAsync("t237p01", Password, null, demo))?.Id);
            Assert.Equal(namedAsStaff, (await accounts.SignInAsync("0398702372", Password, AccountSignIn.Local, demo))?.Id);
            Assert.Equal(namedAsPhone, (await accounts.SignInAsync("0398702373", Password, null, demo))?.Id);
            Assert.Equal(sameName, (await accounts.SignInAsync("0398702374", Password, null, demo))?.Id);
        }
        Assert.Equal(first, (await accounts.SignInAsync(localName, Password, null, true))?.Id);
        Assert.Equal(first, (await accounts.SignInAsync(localName, Password, AccountSignIn.Local, true))?.Id);
        Assert.Null(await accounts.SignInAsync(localName, Password, null, false));
        Assert.Null(await accounts.SignInAsync("0398702371", "wrong password", null, true));
    }

    [Fact(DisplayName = "T-238 FR1 FR2 registration rejects duplicate passports, short passwords, invalid emails and missing codes")]
    public async Task RegistrationAcceptanceChecks()
    {
        await using var db = fixture.CreateContext();
        var accounts = new AccountService(db, TimeProvider.System);

        Assert.Equal("Accounts.Error.Password",
            (await accounts.StartRegistrationAsync(Local("0398702381") with { Password = "1234567" })).Errors["Password"]);
        Assert.Equal("Accounts.Error.Password",
            (await accounts.StartRegistrationAsync(Local("0398702381") with { Password = null })).Errors["Password"]);
        foreach (var email in new[] { "", "traveler.example.test", "traveler@example", "a b@example.test" })
            Assert.Equal("Accounts.Error.Email",
                (await accounts.StartRegistrationAsync(Tourist("T238P01") with { Email = email })).Errors["Email"]);

        await RegisterAsync(accounts, Tourist("T238P01"));
        foreach (var passport in new[] { "T238P01", "t238p01", " t238P01 " })
            Assert.Equal("Accounts.Error.Duplicate",
                (await accounts.StartRegistrationAsync(Tourist(passport))).Errors["Passport"]);

        var pending = (await accounts.StartRegistrationAsync(Local("0398702382"))).Value!;
        foreach (var missing in new string?[] { null, "", "12345" })
            Assert.Equal("Accounts.Error.Code", (await accounts.VerifyRegistrationAsync(pending.ChallengeId, missing)).Errors["Code"]);
        Assert.Null(await accounts.SignInAsync("0398702382", Password, AccountSignIn.Local, false));
        Assert.True((await accounts.VerifyRegistrationAsync(pending.ChallengeId, pending.SimulatedCode)).Success);

        // two people start with the same number before either verifies: only the first verification creates an account
        var firstStart = (await accounts.StartRegistrationAsync(Local("0398702383"))).Value!;
        var secondStart = (await accounts.StartRegistrationAsync(Local("0398702383") with { DisplayName = "Second" })).Value!;
        Assert.True((await accounts.VerifyRegistrationAsync(firstStart.ChallengeId, firstStart.SimulatedCode)).Success);
        Assert.Equal("Accounts.Error.Duplicate",
            (await accounts.VerifyRegistrationAsync(secondStart.ChallengeId, secondStart.SimulatedCode)).Errors[""]);
        Assert.Equal(1, await db.LocalProfiles.CountAsync(row => row.Phone == "0398702383"));
    }

    private static async Task<int> RegisterAsync(AccountService accounts, AccountInput input)
    {
        var started = await accounts.StartRegistrationAsync(input);
        Assert.True(started.Success, string.Join(", ", started.Errors.Values));
        var verified = await accounts.VerifyRegistrationAsync(started.Value!.ChallengeId, started.Value.SimulatedCode);
        Assert.True(verified.Success, string.Join(", ", verified.Errors.Values));
        return verified.Value!.Id;
    }

    private static AccountInput Local(string phone) => new("Test local customer", Password, UserRole.LocalCustomer,
        phone, null, null, null, null, null, null);

    private static AccountInput Tourist(string passport) => new("Test traveler", Password, UserRole.ForeignTourist,
        null, passport, "Japan", "qa@example.test", "Hotel Test", "402", null);

    private sealed class MutableClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}

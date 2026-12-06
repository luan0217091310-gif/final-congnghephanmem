using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Core.Security;

namespace SaigonBite.Data.Services;

public enum AccountSignIn { Local, Tourist, Staff }

public sealed record AccountInput(string? DisplayName, string? Password, UserRole Role, string? Phone,
    string? Passport, string? Nationality, string? Email, string? Hotel, string? Room, int? HubId);
public sealed record AccountProfile(int Id, string Name, UserRole Role, bool Active, byte[] RowVersion,
    string? Phone, string? Passport, string? Nationality, string? Email, string? Hotel, string? Room, int? HubId);
public sealed record AccountIdentity(int Id, string Name, UserRole Role, Guid SessionVersion);
public sealed record RegistrationStart(Guid ChallengeId, UserRole Role, string SimulatedCode);

public sealed partial class AccountService(SaigonBiteDbContext db, TimeProvider clock)
{
    public async Task<AccountIdentity?> SignInAsync(string? login, string? password, AccountSignIn? type,
        bool demoAliases, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(login) || login.Length > 120 || string.IsNullOrEmpty(password) || password.Length > 256)
            return null;
        login = login.Trim();
        var passport = login.ToUpperInvariant();
        var candidates = await db.Users.AsNoTracking().Where(user => user.Active &&
            ((type == null || type == AccountSignIn.Local) && user.Role == UserRole.LocalCustomer &&
                user.LocalProfile != null && user.LocalProfile.OtpVerified &&
                (user.LocalProfile.Phone == login || (demoAliases && user.DisplayName == login)) ||
             (type == null || type == AccountSignIn.Tourist) && user.Role == UserRole.ForeignTourist &&
                user.TouristProfile != null && user.TouristProfile.EmailVerified &&
                (user.TouristProfile.PassportNo == passport || (demoAliases && user.DisplayName == login)) ||
             (type == null || type == AccountSignIn.Staff) && user.Role != UserRole.LocalCustomer &&
                user.Role != UserRole.ForeignTourist && user.DisplayName == login))
            .Select(user => new
            {
                user.UserId, user.DisplayName, user.Role, user.SessionVersion, user.PasswordHash,
                // a customer found only through the demo display-name alias, not through the phone or passport
                Alias = (user.Role == UserRole.LocalCustomer || user.Role == UserRole.ForeignTourist) &&
                        !(user.LocalProfile != null && user.LocalProfile.Phone == login) &&
                        !(user.TouristProfile != null && user.TouristProfile.PassportNo == passport)
            })
            .OrderBy(user => user.Alias).ThenBy(user => user.UserId)
            .Take(3).ToListAsync(ct);

        // Customer display names are not unique. A staff name, phone or passport therefore wins over a demo alias,
        // and among several alias matches the oldest account (the seeded demo account) wins, so a newly registered
        // customer named "admin" or named after another customer's phone cannot lock that account out.
        var exact = candidates.Where(user => !user.Alias).ToList();
        var candidate = exact.Count switch
        {
            1 => exact[0],
            0 => candidates.FirstOrDefault(),
            _ => null
        };
        if (candidate is null) return null;
        return PasswordHasher.Verify(password, candidate.PasswordHash)
            ? new AccountIdentity(candidate.UserId, candidate.DisplayName, candidate.Role, candidate.SessionVersion) : null;
    }

    public Task<AccountIdentity?> SessionAsync(int id, Guid version, CancellationToken ct = default) =>
        db.Users.Where(user => user.UserId == id && user.Active && user.SessionVersion == version)
            .Select(user => new AccountIdentity(user.UserId, user.DisplayName, user.Role, user.SessionVersion))
            .SingleOrDefaultAsync(ct);

    public async Task<ServiceResult<RegistrationStart>> StartRegistrationAsync(AccountInput input,
        CancellationToken ct = default)
    {
        var draft = Normalize(input);
        if (!draft.Role.IsCustomer()) return ServiceResult<RegistrationStart>.Invalid("Role", "Accounts.Error.Role");
        var errors = await ValidateAsync(draft, null, true, ct);
        if (errors.Count > 0) return ServiceResult<RegistrationStart>.Invalid(errors);

        var now = clock.GetUtcNow();
        await db.RegistrationChallenges.Where(challenge => challenge.ExpiresAt <= now).ExecuteDeleteAsync(ct);
        var code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        var id = Guid.NewGuid();
        db.RegistrationChallenges.Add(new RegistrationChallenge
        {
            ChallengeId = id, AttemptsRemaining = 5, ExpiresAt = now.AddMinutes(10),
            DraftJson = JsonSerializer.Serialize(draft with { Password = PasswordHasher.Hash(draft.Password!) }),
            CodeHash = PasswordHasher.Hash(code)
        });
        await db.SaveChangesAsync(ct);
        return ServiceResult<RegistrationStart>.Ok(new RegistrationStart(id, draft.Role, code));
    }

    public async Task<ServiceResult<AccountIdentity>> VerifyRegistrationAsync(Guid id, string? code,
        CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var challenge = await db.RegistrationChallenges.FromSqlInterpolated(
            $"SELECT * FROM [RegistrationChallenges] WITH (UPDLOCK) WHERE [ChallengeId] = {id}").SingleOrDefaultAsync(ct);
        if (challenge is null || challenge.ExpiresAt <= clock.GetUtcNow() || challenge.AttemptsRemaining <= 0)
            return ServiceResult<AccountIdentity>.Invalid("", "Accounts.Error.Expired");
        if (code is not { Length: 6 } || !PasswordHasher.Verify(code, challenge.CodeHash))
        {
            challenge.AttemptsRemaining--;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return ServiceResult<AccountIdentity>.Invalid("Code",
                challenge.AttemptsRemaining == 0 ? "Accounts.Error.Expired" : "Accounts.Error.Code");
        }

        var draft = JsonSerializer.Deserialize<AccountInput>(challenge.DraftJson)!;
        var user = NewUser(draft, draft.Password!);
        db.Users.Add(user);
        db.RegistrationChallenges.Remove(challenge);
        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return ServiceResult<AccountIdentity>.Ok(new AccountIdentity(user.UserId, user.DisplayName, user.Role, user.SessionVersion));
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear();
            return ServiceResult<AccountIdentity>.Invalid("", "Accounts.Error.Duplicate");
        }
    }

    public Task<List<AccountProfile>> ListAsync(CancellationToken ct = default) =>
        Profiles().ToListAsync(ct);

    public Task<AccountProfile?> FindAsync(int id, CancellationToken ct = default) =>
        Profiles(id).SingleOrDefaultAsync(ct);

    public async Task<ServiceResult<bool>> UpdateProfileAsync(int id, string? displayName, string? nationality,
        string? hotel, string? room, byte[] version, CancellationToken ct = default)
    {
        var user = await TrackedUserAsync(id, ct);
        if (user is null || !user.Active) return ServiceResult<bool>.Missing();
        if (!version.AsSpan().SequenceEqual(user.RowVersion)) return ServiceResult<bool>.Stale();
        displayName = displayName?.Trim();
        if (string.IsNullOrEmpty(displayName) || displayName.Length > 120)
            return ServiceResult<bool>.Invalid("DisplayName", "Accounts.Error.Name");
        if (!user.Role.IsCustomer() && displayName != user.DisplayName)
            return ServiceResult<bool>.Invalid("DisplayName", "Accounts.Error.StaffName");
        if (user.TouristProfile is { } tourist)
        {
            var errors = new Dictionary<string, string>();
            ValidateTouristDetails(nationality?.Trim(), hotel?.Trim(), room?.Trim(), errors);
            if (errors.Count > 0) return ServiceResult<bool>.Invalid(errors);
            tourist.Nationality = nationality!.Trim();
            tourist.HotelName = Clean(hotel);
            tourist.Room = Clean(room);
        }
        user.DisplayName = displayName;
        db.Entry(user).Property(row => row.DisplayName).IsModified = true;
        return await SaveAsync(ct);
    }

    public async Task<ServiceResult<bool>> AdminCreateAsync(AccountInput input, CancellationToken ct = default)
    {
        var draft = Normalize(input);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var errors = await ValidateAsync(draft, null, true, ct);
        if (errors.Count > 0) return ServiceResult<bool>.Invalid(errors);
        db.Users.Add(NewUser(draft, PasswordHasher.Hash(draft.Password!)));
        var result = await SaveAsync(ct);
        if (result.Success) await transaction.CommitAsync(ct);
        return result;
    }

    public async Task<ServiceResult<bool>> AdminEditAsync(int id, AccountInput input, byte[] version, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var user = await TrackedUserAsync(id, ct);
        if (user is null) return ServiceResult<bool>.Missing();
        if (!version.AsSpan().SequenceEqual(user.RowVersion)) return ServiceResult<bool>.Stale();
        var draft = Normalize(input with { Role = user.Role });
        var errors = await ValidateAsync(draft, id, false, ct);
        if (errors.Count > 0) return ServiceResult<bool>.Invalid(errors);
        var changesPassword = !string.IsNullOrEmpty(draft.Password);
        if (changesPassword)
            user.PasswordHash = PasswordHasher.Hash(draft.Password!);
        if (changesPassword || user.Role != UserRole.Admin)
            user.SessionVersion = Guid.NewGuid();
        Apply(user, draft);
        var result = await SaveAsync(ct);
        if (result.Success) await transaction.CommitAsync(ct);
        return result;
    }

    public async Task<ServiceResult<bool>> SetActiveAsync(int actorId, int targetId, bool active, byte[] version,
        CancellationToken ct = default)
    {
        if (actorId == targetId && !active) return ServiceResult<bool>.Invalid("", "Accounts.Error.SelfLock");
        var user = await db.Users.SingleOrDefaultAsync(row => row.UserId == targetId, ct);
        if (user is null) return ServiceResult<bool>.Missing();
        if (!version.AsSpan().SequenceEqual(user.RowVersion)) return ServiceResult<bool>.Stale();
        if (user.Active == active) return ServiceResult<bool>.Ok(true);
        user.Active = active;
        user.SessionVersion = Guid.NewGuid();
        return await SaveAsync(ct);
    }

    private IQueryable<AccountProfile> Profiles(int? id = null)
    {
        var query = db.Users.AsNoTracking().OrderBy(user => user.Role).ThenBy(user => user.DisplayName)
            .ThenBy(user => user.UserId).AsQueryable();
        if (id is int userId) query = query.Where(user => user.UserId == userId);
        return query.Select(user => new AccountProfile(user.UserId, user.DisplayName, user.Role, user.Active, user.RowVersion,
            user.LocalProfile == null ? null : user.LocalProfile.Phone,
            user.TouristProfile == null ? null : user.TouristProfile.PassportNo,
            user.TouristProfile == null ? null : user.TouristProfile.Nationality,
            user.TouristProfile == null ? null : user.TouristProfile.Email,
            user.TouristProfile == null ? null : user.TouristProfile.HotelName,
            user.TouristProfile == null ? null : user.TouristProfile.Room,
            user.StaffHub == null ? null : user.StaffHub.HubId));
    }

    private Task<AppUser?> TrackedUserAsync(int id, CancellationToken ct) =>
        db.Users.Include(user => user.LocalProfile).Include(user => user.TouristProfile).Include(user => user.StaffHub)
            .SingleOrDefaultAsync(user => user.UserId == id, ct);

    private async Task<Dictionary<string, string>> ValidateAsync(AccountInput input, int? id, bool requirePassword,
        CancellationToken ct)
    {
        var errors = new Dictionary<string, string>();
        if (string.IsNullOrEmpty(input.DisplayName) || input.DisplayName.Length > 120)
            errors["DisplayName"] = "Accounts.Error.Name";
        if ((requirePassword || !string.IsNullOrEmpty(input.Password)) &&
            (!PasswordHasher.MeetsPolicy(input.Password) || input.Password!.Length > 256))
            errors["Password"] = "Accounts.Error.Password";
        if (!Enum.IsDefined(input.Role)) errors["Role"] = "Accounts.Error.Role";
        if (input.Role == UserRole.LocalCustomer)
        {
            if (!AccountRules.IsMobile(input.Phone)) errors["Phone"] = "Accounts.Error.Phone";
            else if (await db.LocalProfiles.AnyAsync(row => row.Phone == input.Phone && row.UserId != id, ct))
                errors["Phone"] = "Accounts.Error.Duplicate";
        }
        else if (input.Role == UserRole.ForeignTourist)
        {
            if (!AccountRules.IsPassport(input.Passport)) errors["Passport"] = "Accounts.Error.Passport";
            else if (await db.TouristProfiles.AnyAsync(row => row.PassportNo == input.Passport && row.UserId != id, ct))
                errors["Passport"] = "Accounts.Error.Duplicate";
            if (!AccountRules.IsEmail(input.Email)) errors["Email"] = "Accounts.Error.Email";
            ValidateTouristDetails(input.Nationality, input.Hotel, input.Room, errors);
        }
        else
        {
            if (!errors.ContainsKey("DisplayName") && await db.Users.AnyAsync(user => user.UserId != id &&
                user.Role != UserRole.LocalCustomer && user.Role != UserRole.ForeignTourist && user.DisplayName == input.DisplayName, ct))
                errors["DisplayName"] = "Accounts.Error.Duplicate";
            if (input.Role == UserRole.KitchenStaff && !await db.Hubs.AnyAsync(hub => hub.HubId == input.HubId &&
                (hub.Active || db.StaffHubAssignments.Any(row => row.UserId == id && row.HubId == hub.HubId)), ct))
                errors["HubId"] = "Accounts.Error.Hub";
        }
        return errors;
    }

    private static void ValidateTouristDetails(string? nationality, string? hotel, string? room,
        Dictionary<string, string> errors)
    {
        if (string.IsNullOrEmpty(nationality) || nationality.Length > 60) errors["Nationality"] = "Accounts.Error.Nationality";
        if (hotel?.Length > 200) errors["Hotel"] = "Accounts.Error.Hotel";
        if (room?.Length > 40) errors["Room"] = "Accounts.Error.Room";
    }

    private AppUser NewUser(AccountInput draft, string passwordHash)
    {
        var user = new AppUser
        {
            Role = draft.Role, PasswordHash = passwordHash, SessionVersion = Guid.NewGuid(),
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime
        };
        Apply(user, draft);
        return user;
    }

    private static void Apply(AppUser user, AccountInput draft)
    {
        user.DisplayName = draft.DisplayName!;
        if (user.Role == UserRole.LocalCustomer)
        {
            user.LocalProfile ??= new LocalProfile();
            user.LocalProfile.Phone = draft.Phone!;
            user.LocalProfile.OtpVerified = true;
        }
        else if (user.Role == UserRole.ForeignTourist)
        {
            user.TouristProfile ??= new TouristProfile();
            user.TouristProfile.PassportNo = draft.Passport!;
            user.TouristProfile.Nationality = draft.Nationality!;
            user.TouristProfile.Email = draft.Email!;
            user.TouristProfile.EmailVerified = true;
            user.TouristProfile.HotelName = draft.Hotel;
            user.TouristProfile.Room = draft.Room;
        }
        else if (user.Role == UserRole.KitchenStaff)
        {
            user.StaffHub ??= new StaffHubAssignment();
            user.StaffHub.HubId = draft.HubId!.Value;
        }
    }

    private async Task<ServiceResult<bool>> SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return ServiceResult<bool>.Ok(true);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return ServiceResult<bool>.Stale();
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear();
            return ServiceResult<bool>.Invalid("", "Accounts.Error.Duplicate");
        }
    }

    private static AccountInput Normalize(AccountInput input) => input with
    {
        DisplayName = Clean(input.DisplayName), Phone = Clean(input.Phone),
        Passport = Clean(input.Passport) is { } passport && AccountRules.IsPassport(passport)
            ? passport.ToUpperInvariant() : Clean(input.Passport),
        Nationality = Clean(input.Nationality), Email = Clean(input.Email),
        Hotel = Clean(input.Hotel), Room = Clean(input.Room)
    };

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

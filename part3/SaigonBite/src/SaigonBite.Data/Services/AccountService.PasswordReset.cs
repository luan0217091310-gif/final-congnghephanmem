using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Core.Security;

namespace SaigonBite.Data.Services;

/// <param name="ChallengeId">The challenge to verify. For an unknown account it is a fresh id that matches no row, so the
/// page flow is the same whether or not the account exists.</param>
/// <param name="Code">The six-digit code. The web layer emails it to a tourist, or shows it as a simulated SMS for a local customer.</param>
/// <param name="Email">The verified email of a matching tourist account; null otherwise.</param>
/// <param name="Throttled">A code was issued for this account less than a minute ago; no new code was created.</param>
public sealed record PasswordResetStart(Guid ChallengeId, string Code, string? Email, bool Throttled = false);

/// <summary>
/// Forgot password for customer accounts (FR3 extension). Local customers identify themselves by mobile number and tourists by
/// passport number or email, the same identifiers that they verified at registration (BR18). Staff passwords are reset by an Admin.
/// A successful reset changes the session version, so every signed-in session of the account ends (NFR4).
/// </summary>
public sealed partial class AccountService
{
    public static readonly TimeSpan ResetLifetime = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan ResetResendDelay = TimeSpan.FromMinutes(1);
    public const int ResetAttempts = 5;

    public async Task<PasswordResetStart> StartPasswordResetAsync(AccountSignIn type, string? login, CancellationToken ct = default)
    {
        var code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        login = login?.Trim();
        if (type == AccountSignIn.Staff || string.IsNullOrEmpty(login) || login.Length > 254)
            return new(Guid.NewGuid(), code, null);

        var now = clock.GetUtcNow();
        await db.PasswordResetChallenges.Where(challenge => challenge.ExpiresAt <= now).ExecuteDeleteAsync(ct);

        var passport = login.ToUpperInvariant();
        var matches = await db.Users.AsNoTracking().Where(user => user.Active &&
            (type == AccountSignIn.Local && user.Role == UserRole.LocalCustomer && user.LocalProfile != null &&
                user.LocalProfile.OtpVerified && user.LocalProfile.Phone == login ||
             type == AccountSignIn.Tourist && user.Role == UserRole.ForeignTourist && user.TouristProfile != null &&
                user.TouristProfile.EmailVerified &&
                (user.TouristProfile.PassportNo == passport || user.TouristProfile.Email == login)))
            .OrderBy(user => user.UserId)
            .Select(user => new { user.UserId, Email = user.TouristProfile == null ? null : user.TouristProfile.Email })
            .Take(2).ToListAsync(ct);
        // Emails are not unique identifiers (BR18 makes phone and passport unique), so an email shared by two accounts
        // identifies neither of them; the tourist then uses the passport number.
        if (matches.Count != 1) return new(Guid.NewGuid(), code, null);
        var match = matches[0];

        if (await db.PasswordResetChallenges.AnyAsync(challenge => challenge.UserId == match.UserId &&
                challenge.CreatedAt > now - ResetResendDelay, ct))
            return new(Guid.Empty, "", match.Email, Throttled: true);

        await db.PasswordResetChallenges.Where(challenge => challenge.UserId == match.UserId).ExecuteDeleteAsync(ct);
        var id = Guid.NewGuid();
        db.PasswordResetChallenges.Add(new PasswordResetChallenge
        {
            ChallengeId = id, UserId = match.UserId, CodeHash = PasswordHasher.Hash(code),
            CreatedAt = now, ExpiresAt = now + ResetLifetime, AttemptsRemaining = ResetAttempts
        });
        await db.SaveChangesAsync(ct);
        return new(id, code, match.Email);
    }

    public async Task<ServiceResult<bool>> ResetPasswordAsync(Guid id, string? code, string? password, CancellationToken ct = default)
    {
        // The password policy is checked first, so a typing mistake in the new password does not use up a code attempt.
        if (!PasswordHasher.MeetsPolicy(password) || password!.Length > 256)
            return ServiceResult<bool>.Invalid("Password", "Accounts.Error.Password");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var challenge = await db.PasswordResetChallenges.FromSqlInterpolated(
            $"SELECT * FROM [PasswordResetChallenges] WITH (UPDLOCK) WHERE [ChallengeId] = {id}").SingleOrDefaultAsync(ct);
        if (challenge is null || challenge.ExpiresAt <= clock.GetUtcNow() || challenge.AttemptsRemaining <= 0)
            return ServiceResult<bool>.Invalid("", "Accounts.Error.Expired");
        if (code is not { Length: 6 } || !PasswordHasher.Verify(code, challenge.CodeHash))
        {
            challenge.AttemptsRemaining--;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return ServiceResult<bool>.Invalid("Code",
                challenge.AttemptsRemaining == 0 ? "Accounts.Error.Expired" : "Accounts.Error.Code");
        }

        var user = await db.Users.SingleOrDefaultAsync(row => row.UserId == challenge.UserId && row.Active, ct);
        db.PasswordResetChallenges.Remove(challenge);
        if (user is null)
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return ServiceResult<bool>.Invalid("", "Accounts.Error.Expired");
        }
        user.PasswordHash = PasswordHasher.Hash(password);
        user.SessionVersion = Guid.NewGuid();
        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return ServiceResult<bool>.Ok(true);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return ServiceResult<bool>.Stale();
        }
    }
}

using System.Security.Cryptography;

namespace SaigonBite.Core.Security;

/// <summary>
/// BR18 / NFR4: passwords are never stored in clear text. PBKDF2-HMAC-SHA256 with a random 16-byte salt per password.
/// Stored format: PBKDF2$SHA256$iterations$saltBase64$hashBase64 (the iteration count travels with the hash so it can be raised later).
/// </summary>
public static class PasswordHasher
{
    public const int MinimumLength = 8;   // BR18
    private const int Iterations = 120_000;
    private const int SaltSize = 16, KeySize = 32;

    public static bool MeetsPolicy(string? password) => !string.IsNullOrEmpty(password) && password.Length >= MinimumLength;

    public static string Hash(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeySize);
        return $"PBKDF2$SHA256${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(key)}";
    }

    public static bool Verify(string password, string stored)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(stored)) return false;
        var parts = stored.Split('$');
        if (parts.Length != 5 || parts[0] != "PBKDF2" || parts[1] != "SHA256" ||
            !int.TryParse(parts[2], out var iterations) || iterations is <= 0 or > 2_000_000) return false;
        try
        {
            var salt = Convert.FromBase64String(parts[3]);
            var expected = Convert.FromBase64String(parts[4]);
            if (salt.Length != SaltSize || expected.Length != KeySize) return false;
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException) { return false; }
    }
}

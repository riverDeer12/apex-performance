using System.Security.Cryptography;
using System.Text;
using ApexPerformance.API.Database.Entities.Abstract;
using Microsoft.AspNetCore.Identity;

namespace ApexPerformance.API.Database.Entities;

public class User : BaseEntity
{
    // ASP.NET Core Identity hasher: PBKDF2 (HMAC-SHA512, 100 000 iterations,
    // random 128-bit salt), stored as base64 of the Identity V3 format (84 characters).
    private static readonly PasswordHasher<User> Hasher = new();

    // Hashes made before December 2026: unsalted SHA-512 as 128 uppercase hex characters.
    private const int LegacyHashLength = 128;

    public required string UserName { get; set; }
    public required string Email { get; set; }
    public required string Password { get; set; }
    public bool EmailConfirmed { get; set; }
    public ICollection<UserRole> Roles { get; set; } = null!;

    public Administrator Administrator { get; set; } = null!;

    public Client Client { get; set; } = null!;

    public Coach Coach { get; set; } = null!;

    public static User Init(string username, string password, string email)
        => new()
        {
            UserName = username,
            Email = email,
            Password = HashPassword(password),
        };

    /// <summary>
    /// Checks the password against the stored hash. A user whose hash is in
    /// an old format (unsalted SHA-512, or an older Identity format) gets the
    /// password re-hashed with the current hasher on success: the caller only
    /// has to save the changes.
    /// </summary>
    public bool IsValidPassword(string password)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(Password))
            return false;

        if (IsLegacyHash(Password))
        {
            var stored = Encoding.ASCII.GetBytes(Password.ToUpperInvariant());
            var given = Encoding.ASCII.GetBytes(LegacyHashPassword(password));

            if (!CryptographicOperations.FixedTimeEquals(stored, given))
                return false;

            Password = HashPassword(password);
            return true;
        }

        PasswordVerificationResult result;
        try
        {
            result = Hasher.VerifyHashedPassword(this, Password, password);
        }
        catch (FormatException)
        {
            return false;
        }

        switch (result)
        {
            case PasswordVerificationResult.Success:
                return true;
            case PasswordVerificationResult.SuccessRehashNeeded:
                Password = HashPassword(password);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Hash of a new password (always the current format).</summary>
    public static string HashPassword(string password) => Hasher.HashPassword(null!, password);

    /// <summary>The stored hash is in the old unsalted SHA-512 format.</summary>
    public static bool IsLegacyHash(string storedHash)
        => storedHash.Length == LegacyHashLength && storedHash.All(Uri.IsHexDigit);

    // Old format, only for checking hashes stored before the change.
    internal static string LegacyHashPassword(string password) =>
        BitConverter
            .ToString(
                SHA512.HashData(
                    Encoding.UTF8.GetBytes(password)))
            .Replace("-", string.Empty);
}

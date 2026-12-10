using ApexPerformance.API.Constants;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Extensions;
using ApexPerformance.API.Features.Users;

namespace ApexPerformance.Tests;

/// <summary>
/// Salted PBKDF2 hashes, the move of old SHA-512 hashes at login, and the
/// minimum length of new passwords.
/// </summary>
public class PasswordHashingTests
{
    // Fake key for tests only.
    private const string JwtKey = "test-jwt-signing-key-not-a-real-secret-0123456789";

    private static User UserWithHash(string hash) => new() { UserName = "ana", Email = "ana@example.com", Password = hash };

    [Fact]
    public void New_hash_is_salted_and_fits_the_column()
    {
        var first = User.HashPassword("Lozinka-za-test-1");
        var second = User.HashPassword("Lozinka-za-test-1");

        // A random salt: the same password gives a different hash each time.
        Assert.NotEqual(first, second);
        Assert.True(first.Length <= 200, $"Hash has {first.Length} characters, the column has 200.");
        Assert.False(User.IsLegacyHash(first));
    }

    [Fact]
    public void Old_sha512_hash_is_recognised()
    {
        var legacy = User.LegacyHashPassword("Lozinka-za-test-1");

        Assert.Equal(128, legacy.Length);
        Assert.True(User.IsLegacyHash(legacy));
        Assert.True(User.IsLegacyHash(legacy.ToLowerInvariant()));
        Assert.False(User.IsLegacyHash(legacy[..127]));
        Assert.False(User.IsLegacyHash(new string('z', 128)));
    }

    [Fact]
    public void Old_hash_works_once_more_and_is_replaced_by_the_new_one()
    {
        var legacy = User.LegacyHashPassword("Lozinka-za-test-1");
        var user = UserWithHash(legacy);

        Assert.True(user.IsValidPassword("Lozinka-za-test-1"));

        // Re-hashed: the caller saves it with the login.
        Assert.NotEqual(legacy, user.Password);
        Assert.False(User.IsLegacyHash(user.Password));
        Assert.True(user.IsValidPassword("Lozinka-za-test-1"));
        Assert.False(user.IsValidPassword("Lozinka-za-test-2"));
    }

    [Fact]
    public void Wrong_password_leaves_the_old_hash_as_it_is()
    {
        var legacy = User.LegacyHashPassword("Lozinka-za-test-1");
        var user = UserWithHash(legacy);

        Assert.False(user.IsValidPassword("lozinka-za-test-1"));
        Assert.False(user.IsValidPassword(""));
        Assert.Equal(legacy, user.Password);
    }

    [Fact]
    public void New_hash_is_not_changed_by_a_login()
    {
        var user = User.Init("ana", "Lozinka-za-test-1", "ana@example.com");
        var hash = user.Password;

        Assert.True(user.IsValidPassword("Lozinka-za-test-1"));
        Assert.Equal(hash, user.Password);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-hash")]
    [InlineData("AQAAAA")]
    public void Broken_stored_hash_never_matches(string stored)
    {
        var user = UserWithHash(stored);

        Assert.False(user.IsValidPassword("Lozinka-za-test-1"));
        Assert.False(user.IsValidPassword(""));
    }

    [Fact]
    public void Moving_to_the_new_hash_ends_password_links_sent_before_it()
    {
        // The link carries a stamp of the stored hash, so a re-hash at login
        // makes older set-password links invalid (the user knows the password).
        var user = UserWithHash(User.LegacyHashPassword("Lozinka-za-test-1"));
        var stampBefore = PasswordLinkTokens.PasswordStamp(user.Password, JwtKey);

        Assert.True(user.IsValidPassword("Lozinka-za-test-1"));

        Assert.NotEqual(stampBefore, PasswordLinkTokens.PasswordStamp(user.Password, JwtKey));
    }

    // Minimum length ------------------------------------------------------------------

    [Theory]
    [InlineData("", ErrorCodes.Required)]
    [InlineData("a", ErrorCodes.PasswordTooShort)]
    [InlineData("1234567", ErrorCodes.PasswordTooShort)]
    [InlineData("12345678", null)]
    [InlineData("Duga-lozinka-2026", null)]
    public void New_password_has_at_least_8_characters(string password, string? error)
    {
        var reset = new ResetPasswordValidator().Validate(new ResetUserPasswordRequest(password));
        var create = new CreateUserValidator().Validate(
            new CreateUserRequest("ana", password, "ana@example.com", [Guid.NewGuid()]));

        foreach (var result in new[] { reset, create })
        {
            var errors = result.Errors.Select(x => x.ErrorMessage).ToList();
            if (error is null)
                Assert.Empty(errors);
            else
                Assert.Equal([error], errors);
        }
    }

    [Fact]
    public void Password_too_short_has_its_own_validation_code()
    {
        Assert.Equal("1003", ErrorCodes.PasswordTooShort);
        Assert.Equal(8, AuthenticationSettings.MinPasswordLength);
    }
}

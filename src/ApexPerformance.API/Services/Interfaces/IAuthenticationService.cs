using ApexPerformance.API.Database.Entities;

namespace ApexPerformance.API.Services.Interfaces;

public interface IAuthenticationService
{
    /// <summary>
    /// Login token bound to the given user session. With <paramref name="roles"/> the token
    /// has only these roles and their permissions instead of all the user's roles
    /// (a coach logged in as a client, see Features/Authentication/LoginProfiles).
    /// </summary>
    Task<string> GenerateJwtToken(User user, Guid sessionId, DateTime expiresAt,
        IReadOnlyCollection<string>? roles = null);

    DateTime GetTokenExpiration(bool rememberMe);

    /// <summary>
    /// Password link token (no roles or permissions): works only on
    /// the set password call and only until the password changes.
    /// </summary>
    string GenerateSetPasswordToken(User user, TimeSpan validFor);
}
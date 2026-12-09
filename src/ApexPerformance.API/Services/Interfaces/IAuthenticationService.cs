using ApexPerformance.API.Database.Entities;

namespace ApexPerformance.API.Services.Interfaces;

public interface IAuthenticationService
{
    /// <summary>
    /// Login token bound to the given user session.
    /// </summary>
    Task<string> GenerateJwtToken(User user, Guid sessionId, DateTime expiresAt);

    DateTime GetTokenExpiration(bool rememberMe);

    /// <summary>
    /// Password link token (no roles or permissions): works only on
    /// the set password call and only until the password changes.
    /// </summary>
    string GenerateSetPasswordToken(User user, TimeSpan validFor);
}
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Extensions;

public static class UserSessionTokenValidation
{
    /// <summary>
    /// Rejects login tokens whose user session was revoked
    /// (logged in on another device, revoked by administrator
    /// or logged out) or whose account was deleted
    /// (<see cref="UserAccountAccess"/>). Login tokens are recognized by roles.
    /// Password link tokens (<see cref="PasswordLinkTokens"/>) are not
    /// logins: they work only on the set password endpoint and only
    /// while the password they were sent for is unchanged. Older link
    /// tokens without a purpose (no roles either) work only there too,
    /// until they expire.
    /// </summary>
    public static async Task ValidateAsync(TokenValidatedContext context)
    {
        var principal = context.Principal;

        if (principal is null)
            return;

        if (PasswordLinkTokens.HasPurpose(principal))
        {
            await ValidatePasswordLinkAsync(context, principal);
            return;
        }

        if (PasswordLinkTokens.IsLegacyLinkToken(principal))
        {
            if (!PasswordLinkTokens.IsSetPasswordRequest(context.HttpContext.Request))
                context.Fail("Password link token is not a login.");

            return;
        }

        var sessionIdClaim = principal.FindFirst(UserSessionSettings.SessionIdClaim)?.Value;
        var userIdClaim = principal.FindFirst("sub")?.Value;

        // Login tokens issued before sessions were bound to tokens.
        if (!Guid.TryParse(sessionIdClaim, out var sessionId) || !Guid.TryParse(userIdClaim, out var userId))
        {
            context.Fail("Login session is not valid.");
            return;
        }

        var dbContext = context.HttpContext.RequestServices.GetRequiredService<ApexPerformanceContext>();

        var now = DateTimeOffset.UtcNow;

        var closedAccounts = dbContext.Users.Where(UserAccountAccess.IsClosed);

        var isActive = await dbContext.UserSessions
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(x => x.Id == sessionId &&
                           x.UserId == userId &&
                           x.RevokedAt == null &&
                           x.ExpiresAt > now &&
                           !closedAccounts.Any(user => user.Id == x.UserId),
                // Not cancelled with the request: a client leaving while the connection
                // opens would log it as an error, and this check is a single small query.
                CancellationToken.None);

        if (!isActive)
            context.Fail("Login session has ended.");
    }

    private static async Task ValidatePasswordLinkAsync(TokenValidatedContext context, ClaimsPrincipal principal)
    {
        if (principal.FindFirst(PasswordLinkTokens.PurposeClaim)?.Value != PasswordLinkTokens.Purpose ||
            !PasswordLinkTokens.IsSetPasswordRequest(context.HttpContext.Request))
        {
            context.Fail("Token is not a login.");
            return;
        }

        var stamp = principal.FindFirst(PasswordLinkTokens.PasswordStampClaim)?.Value;

        if (string.IsNullOrEmpty(stamp) || !Guid.TryParse(principal.FindFirst("sub")?.Value, out var userId))
        {
            context.Fail("Password link is not valid.");
            return;
        }

        var services = context.HttpContext.RequestServices;
        var dbContext = services.GetRequiredService<ApexPerformanceContext>();
        var signingKey = services.GetRequiredService<IConfiguration>()["JWTSecretKey"] ?? string.Empty;

        var passwordHash = await dbContext.Users
            .AsNoTracking()
            .Where(x => x.Id == userId)
            .Select(x => x.Password)
            .FirstOrDefaultAsync(CancellationToken.None);

        // Password was set (or changed) since the link was sent.
        if (passwordHash is null || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(PasswordLinkTokens.PasswordStamp(passwordHash, signingKey)),
                Encoding.UTF8.GetBytes(stamp)))
        {
            context.Fail("Password link was already used.");
            return;
        }

        if (await UserAccountAccess.IsClosedAsync(dbContext, userId, CancellationToken.None))
            context.Fail("Account was deleted.");
    }
}

using System.Security.Claims;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Extensions;

public static class UserSessionRevocation
{
    /// <summary>
    /// Ends all active sessions of the user, in the apps, on the web and in the webshop,
    /// except the one the request was made with. A request from an emailed password link
    /// has no session, so it ends all of them. Doesn't save: the caller saves the sessions
    /// together with the new password.
    /// </summary>
    public static Task RevokeOtherSessionsAsync(ApexPerformanceContext context, Guid userId,
        ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        Guid? currentSessionId =
            Guid.TryParse(principal.FindFirst(UserSessionSettings.SessionIdClaim)?.Value, out var sessionId)
                ? sessionId
                : null;

        return RevokeSessionsAsync(context, userId, SessionRevokeReasons.PasswordChanged, currentSessionId,
            cancellationToken);
    }

    /// <summary>Ends the user's active sessions on all channels. Doesn't save.</summary>
    public static async Task RevokeSessionsAsync(ApexPerformanceContext context, Guid userId, string reason,
        Guid? exceptSessionId, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;

        var sessions = await context.UserSessions
            .Where(x => x.UserId == userId && x.RevokedAt == null && x.ExpiresAt > now)
            .ToListAsync(cancellationToken);

        foreach (var session in sessions.Where(x => x.Id != exceptSessionId))
        {
            session.RevokedAt = now;
            session.RevokeReason = reason;
        }
    }
}

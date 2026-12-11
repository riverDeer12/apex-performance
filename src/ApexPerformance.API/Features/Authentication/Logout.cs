using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Extensions;
using FastEndpoints;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Authentication;

/// <summary>
/// Ends the session the request token belongs to and deletes the web app's session cookie.
/// Open without a valid login, so the cookie is deleted also when its session has already
/// ended (logged in elsewhere, revoked, expired); only a valid login token ends a session.
/// </summary>
public sealed class LogoutEndpoint : EndpointWithoutRequest
{
    private readonly ApexPerformanceContext _context;

    public LogoutEndpoint(ApexPerformanceContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Post("api/authentication/logout");
        AllowAnonymous();
        Options(x => x.WithTags("Authentication"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        // Anonymous endpoints are not authenticated on their own; this runs the same
        // validation as any other request (header first, then the cookie).
        var authentication = await HttpContext.AuthenticateAsync(JwtBearerDefaults.AuthenticationScheme);

        var sessionIdClaim = authentication.Succeeded
            ? authentication.Principal.FindFirst(UserSessionSettings.SessionIdClaim)?.Value
            : null;

        if (Guid.TryParse(sessionIdClaim, out var sessionId))
        {
            var now = DateTimeOffset.UtcNow;

            await _context.UserSessions
                .Where(x => x.Id == sessionId && x.RevokedAt == null)
                .ExecuteUpdateAsync(x => x
                        .SetProperty(session => session.RevokedAt, now)
                        .SetProperty(session => session.RevokeReason, SessionRevokeReasons.Logout)
                        .SetProperty(session => session.UpdatedAt, now),
                    cancellationToken);
        }

        SessionCookie.Delete(HttpContext.Response);

        await SendNoContentAsync(cancellationToken);
    }
}

using ApexPerformance.API.Extensions;
using System.Linq.Expressions;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Services;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using FastEndpoints.Security;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Authentication;

/// <param name="Profile">
/// Coaches choose "Coach" or "Client" (see <see cref="LoginProfiles"/>); empty logs a coach in as a coach.
/// </param>
public sealed record LoginRequest(string Username, string Password, bool RememberMe, string? Profile = null);

/// <param name="Profile">Profile this login uses ("Coach" or "Client"), null when the user has no choice.</param>
/// <param name="Profiles">
/// Profiles the user can choose from ("Coach", "Client"), empty when there is no choice. The apps show
/// the choice when there are several and log in again with the chosen one if it is not <paramref name="Profile"/>.
/// </param>
public sealed record LoginResponse(string Token, string? Profile = null, IReadOnlyList<string>? Profiles = null);

public sealed class LoginEndpoint : Endpoint<LoginRequest, LoginResponse>
{
    private readonly ApexPerformanceContext _context;
    private readonly IAuthenticationService _authenticationService;

    public LoginEndpoint(ApexPerformanceContext context, IConfiguration configuration,
        IAuthenticationService authenticationService)
    {
        _context = context;
        _authenticationService = authenticationService;
    }

    public override void Configure()
    {
        Post("api/authentication/login");
        AllowAnonymous();
        Options(x => x.WithTags("Authentication").RequireRateLimiting(RateLimiting.Login));
    }

    public override async Task HandleAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        var user = await _context.Users
            .Include(x => x.Roles).ThenInclude(userRole => userRole.Role)
            .FirstOrDefaultAsync(x => x.UserName == request.Username, cancellationToken);

        // A deleted account gets the same answer as one that never existed.
        if (user is null || await UserAccountAccess.IsClosedAsync(_context, user.Id, cancellationToken))
            ThrowError(ErrorCodes.UserNotFound);

        if (!user.IsValidPassword(request.Password))
            ThrowError(ErrorCodes.WrongUserNameOrPassword);

        var userRoles = user.Roles.Select(x => x.Role.Name).ToList();

        var profiles = LoginProfiles.Available(userRoles);

        if (!LoginProfiles.TryResolve(profiles, request.Profile, out var profile))
            ThrowError(ErrorCodes.UnauthorizedAction);

        if (profile == LoginProfiles.Client &&
            await LoginProfiles.EnsureOwnClientProfile(_context, user.Id, cancellationToken) is null)
            ThrowError(ErrorCodes.NotFound);

        var expiresAt = _authenticationService.GetTokenExpiration(request.RememberMe);

        var session = await StartUserSession(user.Id, request.RememberMe, expiresAt, cancellationToken);

        var jwtToken = await _authenticationService.GenerateJwtToken(user, session.Id, expiresAt,
            profile is null ? null : LoginProfiles.TokenRoles(userRoles, profile));

        // The web app logs in with the cookie; the apps keep using the token in the body.
        SessionCookie.Append(HttpContext.Response, jwtToken, expiresAt);

        await SendAsync(new LoginResponse(jwtToken, profile, profiles), cancellation: cancellationToken);
    }

    /// <summary>
    /// User can be logged in on only one device at a time,
    /// so logging in ends all other active sessions of the user
    /// and the new session is the only one its token is valid for.
    /// </summary>
    private async Task<UserSession> StartUserSession(Guid userId, bool rememberMe, DateTime expiresAt,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;

        await _context.UserSessions
            // The webshop has its own sessions, logging in here doesn't end them.
            .Where(x => x.UserId == userId && x.Channel == null && x.RevokedAt == null && x.ExpiresAt > now)
            .ExecuteUpdateAsync(x => x
                    .SetProperty(session => session.RevokedAt, now)
                    .SetProperty(session => session.RevokeReason, SessionRevokeReasons.NewLogin)
                    .SetProperty(session => session.UpdatedAt, now)
                    .SetProperty(session => session.UpdatedBy, userId),
                cancellationToken);

        var userAgent = HttpContext.Request.Headers.UserAgent.ToString();

        var session = new UserSession
        {
            UserId = userId,
            IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
            UserAgent = userAgent.Length > 512 ? userAgent[..512] : userAgent,
            RememberMe = rememberMe,
            ExpiresAt = expiresAt,
            // Login is anonymous request, so audit
            // fields are set to user that logged in.
            CreatedBy = userId,
            UpdatedBy = userId
        };

        _context.UserSessions.Add(session);

        var result = await _context.SaveChangesAsync(cancellationToken);

        if (result == 0)
            ThrowError(ErrorCodes.SavingError);

        return session;
    }
}

public sealed class LoginRequestValidator : Validator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Username).NotEmpty();
        RuleFor(x => x.Password).NotEmpty();
        RuleFor(x => x.Profile)
            .Must(x => x is null or LoginProfiles.Coach or LoginProfiles.Client)
            .WithMessage("Profile must be Coach or Client.");
    }
}
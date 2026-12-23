using System.Security.Claims;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Extensions;
using ApexPerformance.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.Tests;

/// <summary>Setting a new password logs the user out everywhere else.</summary>
public class PasswordChangeSessionsTests
{
    private readonly ApexPerformanceContext _db = new(
        new DbContextOptionsBuilder<ApexPerformanceContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options,
        RecordingProxy<ICurrentUserService>.Create().Fake);

    private readonly Guid _userId = Guid.NewGuid();

    private UserSession AddSession(Guid? userId = null, string? channel = null, int expiresInHours = 24)
    {
        var session = new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = userId ?? _userId,
            Channel = channel,
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(expiresInHours)
        };
        _db.UserSessions.Add(session);
        _db.SaveChanges();
        return session;
    }

    private async Task Revoke(UserSession? current)
    {
        var claims = current is null
            ? Array.Empty<Claim>()
            : [new Claim(UserSessionSettings.SessionIdClaim, current.Id.ToString())];

        await UserSessionRevocation.RevokeOtherSessionsAsync(_db, _userId,
            new ClaimsPrincipal(new ClaimsIdentity(claims)), CancellationToken.None);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    private UserSession Saved(UserSession session) => _db.UserSessions.AsNoTracking().Single(x => x.Id == session.Id);

    [Fact]
    public async Task Changing_the_password_keeps_only_the_session_it_was_changed_in()
    {
        var current = AddSession();
        var other = AddSession();
        var shop = AddSession(channel: UserSessionChannels.Shop);

        await Revoke(current);

        Assert.Null(Saved(current).RevokedAt);
        Assert.All(new[] { other, shop }, x =>
        {
            Assert.NotNull(Saved(x).RevokedAt);
            Assert.Equal(SessionRevokeReasons.PasswordChanged, Saved(x).RevokeReason);
        });
    }

    [Fact]
    public async Task Setting_the_password_from_an_emailed_link_ends_all_sessions()
    {
        var app = AddSession();
        var shop = AddSession(channel: UserSessionChannels.Shop);

        await Revoke(current: null);

        Assert.NotNull(Saved(app).RevokedAt);
        Assert.NotNull(Saved(shop).RevokedAt);
    }

    [Fact]
    public async Task Other_users_and_ended_sessions_are_left_alone()
    {
        var otherUser = AddSession(userId: Guid.NewGuid());
        var expired = AddSession(expiresInHours: -1);
        var loggedOut = AddSession();
        loggedOut.RevokedAt = DateTimeOffset.UtcNow.AddHours(-2);
        loggedOut.RevokeReason = SessionRevokeReasons.Logout;
        await _db.SaveChangesAsync();

        await Revoke(current: null);

        Assert.Null(Saved(otherUser).RevokedAt);
        Assert.Null(Saved(expired).RevokedAt);
        Assert.Equal(SessionRevokeReasons.Logout, Saved(loggedOut).RevokeReason);
    }
}

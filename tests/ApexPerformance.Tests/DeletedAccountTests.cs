using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Extensions;
using ApexPerformance.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.Tests;

/// <summary>A deleted user, coach or client can't log in and their sessions end.</summary>
public class DeletedAccountTests
{
    private readonly ApexPerformanceContext _db = new(
        new DbContextOptionsBuilder<ApexPerformanceContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options,
        RecordingProxy<ICurrentUserService>.Create().Fake);

    // Profiles: null = none, false = active, true = deleted.
    private Guid AddUser(bool deleted = false, bool? client = null, bool? coach = null, bool? administrator = null,
        string role = UserRoles.Client)
    {
        var user = User.Init(Guid.NewGuid().ToString(), "test-password", "test@example.com");
        user.Id = Guid.NewGuid();
        user.IsDeleted = deleted;
        _db.Users.Add(user);
        _db.UserRoles.Add(new UserRole { User = user, Role = new Role { Id = Guid.NewGuid(), Name = role, Description = "" } });

        if (client is { } clientDeleted)
            _db.Clients.Add(new Client
            {
                FirstName = "A", LastName = "B", Email = "", Phone = "", UserId = user.Id, IsDeleted = clientDeleted
            });
        if (coach is { } coachDeleted)
            _db.Coaches.Add(new Coach
            {
                FirstName = "A", LastName = "B", Email = "", Phone = "", UserId = user.Id, IsDeleted = coachDeleted
            });
        if (administrator is { } administratorDeleted)
            _db.Administrators.Add(new Administrator
            {
                FirstName = "A", LastName = "B", UserId = user.Id, IsDeleted = administratorDeleted
            });

        _db.SaveChanges();
        _db.ChangeTracker.Clear();
        return user.Id;
    }

    private Task<bool> IsClosed(Guid userId) => UserAccountAccess.IsClosedAsync(_db, userId, CancellationToken.None);

    [Fact]
    public async Task Deleted_user_is_closed_whatever_the_profile()
    {
        Assert.True(await IsClosed(AddUser(deleted: true)));
        Assert.True(await IsClosed(AddUser(deleted: true, client: false)));
        Assert.True(await IsClosed(AddUser(deleted: true, administrator: false, role: UserRoles.SuperAdmin)));
    }

    [Fact]
    public async Task Deleted_client_or_coach_is_closed()
    {
        Assert.True(await IsClosed(AddUser(client: true)));
        Assert.True(await IsClosed(AddUser(coach: true, role: UserRoles.Coach)));
        // Their own client profile doesn't keep a deleted coach logged in as a coach.
        Assert.True(await IsClosed(AddUser(coach: true, client: false, role: UserRoles.Coach)));
    }

    [Fact]
    public async Task Everyone_else_can_log_in()
    {
        Assert.False(await IsClosed(AddUser(client: false)));
        Assert.False(await IsClosed(AddUser(coach: false, role: UserRoles.Coach)));
        // A coach whose own client profile was deleted: logging in as a client restores it.
        Assert.False(await IsClosed(AddUser(coach: false, client: true, role: UserRoles.Coach)));
        Assert.False(await IsClosed(AddUser(administrator: false, client: true, role: UserRoles.Administrator)));
        Assert.False(await IsClosed(AddUser(client: true, role: UserRoles.SuperAdmin)));
        // Made on the users page, without a profile.
        Assert.False(await IsClosed(AddUser(role: UserRoles.Administrator)));
    }

    [Fact]
    public async Task Sessions_end_only_when_the_account_was_closed()
    {
        var closed = AddUser(client: true);
        var coach = AddUser(coach: false, client: true, role: UserRoles.Coach);

        foreach (var userId in new[] { closed, coach })
        foreach (var channel in new[] { null, UserSessionChannels.Shop })
            _db.UserSessions.Add(new UserSession
            {
                Id = Guid.NewGuid(), UserId = userId, Channel = channel, ExpiresAt = DateTimeOffset.UtcNow.AddDays(1)
            });
        _db.SaveChanges();

        await UserAccountAccess.EndSessionsIfClosedAsync(_db, closed, CancellationToken.None);
        await UserAccountAccess.EndSessionsIfClosedAsync(_db, coach, CancellationToken.None);
        _db.ChangeTracker.Clear();

        var sessions = _db.UserSessions.AsNoTracking().ToList();
        Assert.All(sessions.Where(x => x.UserId == closed), x =>
        {
            Assert.NotNull(x.RevokedAt);
            Assert.Equal(SessionRevokeReasons.Administrator, x.RevokeReason);
        });
        Assert.All(sessions.Where(x => x.UserId == coach), x => Assert.Null(x.RevokedAt));
    }

    [Fact]
    public void Sql_reads_deleted_profiles_too()
    {
        using var context = new ApexPerformanceContext(new DbContextOptionsBuilder<ApexPerformanceContext>()
            .UseSqlServer("Server=unused;Database=unused").Options, RecordingProxy<ICurrentUserService>.Create().Fake);
        var closed = context.Users.Where(UserAccountAccess.IsClosed);

        // The query of UserSessionTokenValidation. A query filter would hide deleted profiles
        // by joining only rows WHERE [IsDeleted] = 0.
        var sql = context.UserSessions.IgnoreQueryFilters()
            .Where(x => !closed.Any(user => user.Id == x.UserId)).ToQueryString();

        Assert.Contains("[Coaches]", sql);
        Assert.Contains("[Clients]", sql);
        Assert.DoesNotContain("WHERE [c].[IsDeleted] = CAST(0 AS bit)", sql);
        Assert.DoesNotContain("WHERE [c0].[IsDeleted] = CAST(0 AS bit)", sql);
    }
}

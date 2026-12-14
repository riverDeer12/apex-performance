using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Features.Authentication;
using ApexPerformance.API.Features.Profile;
using ApexPerformance.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.Tests;

/// <summary>
/// A coach logs in as a coach or as a client (own client profile on the same account);
/// users who are not coaches have no choice.
/// </summary>
public class LoginProfilesTests
{
    private sealed class FakeUser(Guid userId, params string[] roles) : ICurrentUserService
    {
        public Guid UserId { get; } = userId;
        public bool LoggedUserHasRole(string requiredRole) => roles.Contains(requiredRole);
    }

    private static ApexPerformanceContext NewContext(Guid userId) => new(
        new DbContextOptionsBuilder<ApexPerformanceContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options,
        new FakeUser(userId));

    [Fact]
    public void Coach_can_choose_coach_or_client()
    {
        Assert.Equal(new[] { LoginProfiles.Coach, LoginProfiles.Client }, LoginProfiles.Available([UserRoles.Coach]));
        Assert.Equal(new[] { LoginProfiles.Coach, LoginProfiles.Client },
            LoginProfiles.Available([UserRoles.Administrator, UserRoles.Coach]));
    }

    [Theory]
    [InlineData(UserRoles.Client)]
    [InlineData(UserRoles.Administrator)]
    [InlineData(UserRoles.SuperAdmin)]
    public void Others_have_no_choice(string role) => Assert.Empty(LoginProfiles.Available([role]));

    [Fact]
    public void Coach_without_profile_logs_in_as_coach()
    {
        Assert.True(LoginProfiles.TryResolve(LoginProfiles.Available([UserRoles.Coach]), null, out var profile));
        Assert.Equal(LoginProfiles.Coach, profile);
    }

    [Fact]
    public void Coach_can_log_in_as_client()
    {
        Assert.True(LoginProfiles.TryResolve(LoginProfiles.Available([UserRoles.Coach]), "Client", out var profile));
        Assert.Equal(LoginProfiles.Client, profile);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("Client", true)]
    [InlineData("Coach", false)]
    public void Client_logs_in_as_client_without_choice(string? requested, bool ok)
    {
        Assert.Equal(ok, LoginProfiles.TryResolve(LoginProfiles.Available([UserRoles.Client]), requested,
            out var profile));
        Assert.Null(profile);
    }

    [Fact]
    public void As_client_the_token_has_only_the_client_role()
    {
        Assert.Equal(new[] { UserRoles.Client },
            LoginProfiles.TokenRoles([UserRoles.Administrator, UserRoles.Coach], LoginProfiles.Client));
        Assert.Equal(new[] { UserRoles.Administrator, UserRoles.Coach },
            LoginProfiles.TokenRoles([UserRoles.Administrator, UserRoles.Coach], LoginProfiles.Coach));
    }

    [Fact]
    public async Task First_client_login_creates_own_client_profile_linked_to_the_coach()
    {
        var userId = Guid.NewGuid();
        await using var context = NewContext(userId);
        var coach = new Coach
        {
            Id = Guid.NewGuid(), UserId = userId, FirstName = "Ivan", LastName = "Kovač",
            Email = "ivan@example.com", Phone = "091"
        };
        context.Coaches.Add(coach);
        await context.SaveChangesAsync();

        var client = await LoginProfiles.EnsureOwnClientProfile(context, userId, CancellationToken.None);
        // Second login reuses the same profile.
        var again = await LoginProfiles.EnsureOwnClientProfile(context, userId, CancellationToken.None);

        Assert.NotNull(client);
        Assert.Equal(client!.Id, again!.Id);
        Assert.Equal(userId, client.UserId);
        Assert.Equal("Ivan", client.FirstName);
        Assert.Equal(0, client.Credits);
        Assert.Single(await context.Clients.ToListAsync());
        var link = Assert.Single(await context.CoachClients.ToListAsync());
        Assert.Equal((coach.Id, client.Id), (link.CoachId, link.ClientId));
    }

    [Fact]
    public async Task Deleted_own_client_profile_is_restored()
    {
        var userId = Guid.NewGuid();
        await using var context = NewContext(userId);
        context.Coaches.Add(new Coach
        {
            Id = Guid.NewGuid(), UserId = userId, FirstName = "Ivan", LastName = "Kovač",
            Email = "ivan@example.com", Phone = "091"
        });
        var deleted = new Client
        {
            Id = Guid.NewGuid(), UserId = userId, FirstName = "Ivan", LastName = "Kovač",
            Email = "ivan@example.com", Phone = "091"
        };
        deleted.Delete();
        context.Clients.Add(deleted);
        await context.SaveChangesAsync();

        var client = await LoginProfiles.EnsureOwnClientProfile(context, userId, CancellationToken.None);

        Assert.Equal(deleted.Id, client!.Id);
        Assert.False(client.IsDeleted);
    }

    [Fact]
    public async Task Without_coach_there_is_no_own_client_profile()
    {
        var userId = Guid.NewGuid();
        await using var context = NewContext(userId);

        Assert.Null(await LoginProfiles.EnsureOwnClientProfile(context, userId, CancellationToken.None));
    }

    [Fact]
    public void Profile_type_follows_the_login()
    {
        Assert.True(ProfileQueries.IsCoachLoggedInAsClient(new FakeUser(Guid.Empty, UserRoles.Client)));
        Assert.False(ProfileQueries.IsCoachLoggedInAsClient(new FakeUser(Guid.Empty, UserRoles.Coach)));
        Assert.False(ProfileQueries.IsCoachLoggedInAsClient(
            new FakeUser(Guid.Empty, UserRoles.Coach, UserRoles.Client)));
    }
}

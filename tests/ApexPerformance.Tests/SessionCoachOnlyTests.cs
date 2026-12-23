using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Features.Appointments.RecurringAppointments;
using ApexPerformance.API.Features.Trainings;
using ApexPerformance.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.Tests;

/// <summary>
/// Since the session of 21.12.2026 saved from the superadmin account, only a client's own coach
/// starts and ends trainings and saves sessions; generating next week skips only the clients
/// without credits, not the whole appointment.
/// </summary>
public class SessionCoachOnlyTests
{
    private readonly ApexPerformanceContext _db = new(
        new DbContextOptionsBuilder<ApexPerformanceContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options,
        RecordingProxy<ICurrentUserService>.Create().Fake);

    private sealed class LoggedIn(Guid userId, params string[] roles) : ICurrentUserService
    {
        public Guid UserId => userId;
        public bool LoggedUserHasRole(string requiredRole) => roles.Contains(requiredRole);
    }

    private Guid AddUser(string userName)
    {
        var user = User.Init(userName, "test-password", "test@example.com");
        user.Id = Guid.NewGuid();
        _db.Users.Add(user);
        _db.SaveChanges();
        return user.Id;
    }

    private Client AddClient(int credits = 1)
    {
        var client = new Client { FirstName = "A", LastName = "B", Email = "", Phone = "", UserId = AddUser("klijent"), Credits = credits };
        _db.Clients.Add(client);
        _db.SaveChanges();
        return client;
    }

    private Guid AddCoach(params Guid[] clientIds)
    {
        var userId = AddUser("trener");
        var coach = new Coach { FirstName = "C", LastName = "D", Email = "", Phone = "", UserId = userId };
        _db.Coaches.Add(coach);
        foreach (var clientId in clientIds)
            _db.CoachClients.Add(new CoachClient { CoachId = coach.Id, ClientId = clientId });
        _db.SaveChanges();
        return userId;
    }

    [Fact]
    public async Task The_clients_coach_may_start_and_end_trainings()
    {
        var client = AddClient();
        var coachUserId = AddCoach(client.Id);

        Assert.True(await TrainingAccess.IsCoachOfClient(_db, new LoggedIn(coachUserId, UserRoles.Coach), client.Id,
            CancellationToken.None));
    }

    [Fact]
    public async Task Another_coach_may_not()
    {
        var client = AddClient();
        AddCoach(client.Id);
        var otherCoach = AddCoach();

        Assert.False(await TrainingAccess.IsCoachOfClient(_db, new LoggedIn(otherCoach, UserRoles.Coach), client.Id,
            CancellationToken.None));
    }

    [Theory]
    [InlineData(UserRoles.SuperAdmin)]
    [InlineData(UserRoles.Administrator)]
    public async Task Administrators_who_dont_coach_the_client_may_not(string role)
    {
        var client = AddClient();
        AddCoach(client.Id);

        Assert.False(await TrainingAccess.IsCoachOfClient(_db, new LoggedIn(AddUser("admin"), role), client.Id,
            CancellationToken.None));
    }

    [Fact]
    public async Task An_administrator_who_coaches_the_client_may()
    {
        var client = AddClient();
        var userId = AddCoach(client.Id);

        Assert.True(await TrainingAccess.IsCoachOfClient(_db,
            new LoggedIn(userId, UserRoles.Administrator, UserRoles.Coach), client.Id, CancellationToken.None));
    }

    [Fact]
    public void Generating_skips_only_the_clients_without_credits()
    {
        var withCredit = new Client { Id = Guid.NewGuid(), FirstName = "A", LastName = "B", Email = "", Phone = "", Credits = 3 };
        var without = new Client { Id = Guid.NewGuid(), FirstName = "C", LastName = "D", Email = "", Phone = "", Credits = 0 };

        var (withCredits, withoutCredits) = RecurringCredits.Split([withCredit, without],
            new Dictionary<Guid, int> { [withCredit.Id] = 3, [without.Id] = 0 });

        Assert.Equal([withCredit], withCredits);
        Assert.Equal([without], withoutCredits);
    }

    [Fact]
    public void Credits_used_by_an_earlier_appointment_of_the_week_count()
    {
        var client = new Client { Id = Guid.NewGuid(), FirstName = "A", LastName = "B", Email = "", Phone = "", Credits = 1 };

        var (withCredits, withoutCredits) = RecurringCredits.Split([client], new Dictionary<Guid, int> { [client.Id] = 0 });

        Assert.Empty(withCredits);
        Assert.Equal([client], withoutCredits);
    }
}

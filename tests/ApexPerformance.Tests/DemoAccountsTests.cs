using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Features.Clients;
using ApexPerformance.API.Features.Trainings;
using ApexPerformance.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.Tests;

/// <summary>
/// Demo accounts (user name with "demo") stay apart from real ones: coaches and
/// administrators don't see or pick demo clients, a demo coach sees only demo clients.
/// </summary>
public class DemoAccountsTests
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

    private (Guid UserId, Guid ClientId) AddClient(string userName)
    {
        var userId = AddUser(userName);
        var client = new Client { FirstName = "A", LastName = "B", Email = "", Phone = "", UserId = userId };
        _db.Clients.Add(client);
        _db.SaveChanges();
        return (userId, client.Id);
    }

    private (Guid UserId, Guid CoachId) AddCoach(string userName, params Guid[] clientIds)
    {
        var userId = AddUser(userName);
        var coach = new Coach { FirstName = "C", LastName = "D", Email = "", Phone = "", UserId = userId };
        _db.Coaches.Add(coach);
        foreach (var clientId in clientIds)
            _db.CoachClients.Add(new CoachClient { CoachId = coach.Id, ClientId = clientId });
        _db.SaveChanges();
        return (userId, coach.Id);
    }

    private async Task<List<Guid>> Visible(ICurrentUserService user)
        => await (await _db.Clients.VisibleTo(_db, user, CancellationToken.None))
            .Select(x => x.Id).ToListAsync();

    [Theory]
    [InlineData("demo.klijent", true)]
    [InlineData("Apple-DEMO", true)]
    [InlineData("ana.horvat", false)]
    [InlineData(null, false)]
    public void Demo_is_a_user_name_with_demo(string? userName, bool demo)
        => Assert.Equal(demo, DemoAccounts.IsDemo(userName));

    [Fact]
    public async Task Coaches_and_administrators_see_only_their_side_super_admin_sees_all()
    {
        var real = AddClient("ana.horvat").ClientId;
        var demo = AddClient("Demo.Klijent").ClientId;
        var coach = AddCoach("marko.trener").UserId;
        var demoCoach = AddCoach("demo.trener").UserId;
        var admin = AddUser("admin.studio");
        var superAdmin = AddUser("superadmin");

        Assert.Equal([real], await Visible(new LoggedIn(coach, UserRoles.Coach)));
        Assert.Equal([real], await Visible(new LoggedIn(admin, UserRoles.Administrator)));
        Assert.Equal([demo], await Visible(new LoggedIn(demoCoach, UserRoles.Coach)));
        Assert.Equal(2, (await Visible(new LoggedIn(superAdmin, UserRoles.SuperAdmin))).Count);
    }

    [Fact]
    public async Task Coach_cannot_manage_a_demo_client_even_when_assigned()
    {
        var demo = AddClient("demo.klijent").ClientId;
        var real = AddClient("ana.horvat").ClientId;
        var coach = new LoggedIn(AddCoach("marko.trener", demo, real).UserId, UserRoles.Coach);
        var demoCoach = new LoggedIn(AddCoach("demo.trener", demo, real).UserId, UserRoles.Coach);
        var admin = new LoggedIn(AddUser("admin.studio"), UserRoles.Administrator);
        var superAdmin = new LoggedIn(AddUser("superadmin"), UserRoles.SuperAdmin);

        Assert.False(await TrainingAccess.CanManageClient(_db, coach, demo, CancellationToken.None));
        Assert.True(await TrainingAccess.CanManageClient(_db, coach, real, CancellationToken.None));
        Assert.True(await TrainingAccess.CanManageClient(_db, demoCoach, demo, CancellationToken.None));
        Assert.False(await TrainingAccess.CanManageClient(_db, demoCoach, real, CancellationToken.None));
        Assert.False(await TrainingAccess.CanManageClient(_db, admin, demo, CancellationToken.None));
        Assert.True(await TrainingAccess.CanManageClient(_db, superAdmin, demo, CancellationToken.None));
    }

    [Fact]
    public async Task Picking_clients_for_an_appointment()
    {
        var demo = AddClient("demo.klijent").ClientId;
        var real = AddClient("ana.horvat").ClientId;
        var coach = new LoggedIn(AddCoach("marko.trener").UserId, UserRoles.Coach);

        Assert.True(await DemoAccounts.CanPick(_db, coach, [real], CancellationToken.None));
        Assert.False(await DemoAccounts.CanPick(_db, coach, [real, demo], CancellationToken.None));
        Assert.True(await DemoAccounts.CanPick(_db, coach, [], CancellationToken.None));
    }

    [Fact]
    public async Task Demo_client_goes_only_with_a_demo_coach()
    {
        var demo = AddClient("demo.klijent").ClientId;
        var real = AddClient("ana.horvat").ClientId;
        var coach = AddCoach("marko.trener").CoachId;
        var demoCoach = AddCoach("demo.trener").CoachId;

        Assert.True(await DemoAccounts.SameSide(_db, [coach], [real], CancellationToken.None));
        Assert.True(await DemoAccounts.SameSide(_db, [demoCoach], [demo], CancellationToken.None));
        Assert.False(await DemoAccounts.SameSide(_db, [coach], [demo], CancellationToken.None));
        Assert.False(await DemoAccounts.SameSide(_db, [demoCoach], [real], CancellationToken.None));
        Assert.False(await DemoAccounts.SameSide(_db, [coach, demoCoach], [], CancellationToken.None));
    }
}

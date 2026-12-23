using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Features.Trainings;
using ApexPerformance.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.Tests;

/// <summary>
/// The signature of a training: who created, started, ended and completed it, with clients seeing
/// only coaches by name.
/// </summary>
public class TrainingSignatureTests
{
    private readonly ApexPerformanceContext _db = new(
        new DbContextOptionsBuilder<ApexPerformanceContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options,
        RecordingProxy<ICurrentUserService>.Create().Fake);

    private Guid AddUser(string userName)
    {
        var user = User.Init(userName, "test-password", "test@example.com");
        user.Id = Guid.NewGuid();
        _db.Users.Add(user);
        _db.SaveChanges();
        return user.Id;
    }

    private Guid AddCoach(string first, string last)
    {
        var userId = AddUser(first.ToLowerInvariant());
        _db.Coaches.Add(new Coach { FirstName = first, LastName = last, Email = "", Phone = "", UserId = userId });
        _db.SaveChanges();
        return userId;
    }

    private Guid AddAdministrator(string first, string last)
    {
        var userId = AddUser(first.ToLowerInvariant());
        _db.Administrators.Add(new Administrator { FirstName = first, LastName = last, UserId = userId });
        _db.SaveChanges();
        return userId;
    }

    private static Training Training(Guid createdBy, Guid? startedBy = null, Guid? endedBy = null, Guid? completedBy = null)
        => new()
        {
            Name = "Gornji dio tijela A", Client = null!, CreatedBy = createdBy,
            StartedBy = startedBy, EndedBy = endedBy, CompletedBy = completedBy
        };

    [Fact]
    public async Task Staff_see_every_name_and_role()
    {
        var coach = AddCoach("Ivan", "Horvat");
        var admin = AddAdministrator("Ana", "Admin");
        var training = Training(admin, coach, coach, coach);

        var signature = (await TrainingPeople.LoadAsync(_db, [training], false, CancellationToken.None)).SignatureOf(training);

        Assert.Equal(new TrainingPersonResponse("Ana Admin", TrainingPeople.Administrator), signature.CreatedBy);
        Assert.Equal(new TrainingPersonResponse("Ivan Horvat", TrainingPeople.Coach), signature.StartedBy);
        Assert.Equal(signature.StartedBy, signature.CompletedBy);
    }

    [Fact]
    public async Task Clients_see_coaches_by_name_and_the_rest_as_the_studio()
    {
        var coach = AddCoach("Ivan", "Horvat");
        var superadmin = AddUser("superadmin");
        var training = Training(superadmin, coach);

        var signature = (await TrainingPeople.LoadAsync(_db, [training], true, CancellationToken.None)).SignatureOf(training);

        Assert.Equal(new TrainingPersonResponse(null, TrainingPeople.Staff), signature.CreatedBy);
        Assert.Equal("Ivan Horvat", signature.StartedBy?.Name);
    }

    [Fact]
    public async Task A_coach_who_is_also_an_administrator_signs_as_the_coach()
    {
        var userId = AddCoach("Ivan", "Horvat");
        _db.Administrators.Add(new Administrator { FirstName = "Ivan", LastName = "Horvat", UserId = userId });
        _db.SaveChanges();
        var training = Training(userId);

        var signature = (await TrainingPeople.LoadAsync(_db, [training], false, CancellationToken.None)).SignatureOf(training);

        Assert.Equal(TrainingPeople.Coach, signature.CreatedBy?.Role);
    }

    [Fact]
    public async Task Steps_not_done_or_done_before_the_signature_are_empty()
    {
        var coach = AddCoach("Ivan", "Horvat");
        var training = Training(coach);

        var signature = (await TrainingPeople.LoadAsync(_db, [training], false, CancellationToken.None)).SignatureOf(training);

        Assert.Null(signature.StartedBy);
        Assert.Null(signature.EndedBy);
        Assert.Null(signature.CompletedBy);
    }
}

using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Features.Trainings;
using ApexPerformance.API.Services.Implementation;
using ApexPerformance.API.Services.Interfaces;
using ApexPerformance.API.Utilities;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.Tests;

public class TrainingAlertsQueryTests
{
    private sealed class NoUser : ICurrentUserService
    {
        public Guid UserId => Guid.Empty;
        public bool LoggedUserHasRole(string requiredRole) => false;
    }

    private static readonly TimeSpan Cet = TimeSpan.FromHours(1);
    private static DateTimeOffset At(int hour, int minute, int day = 21) => new(2026, 12, day, hour, minute, 0, Cet);

    [Fact]
    public async Task Lists_the_trainings_of_the_day_with_who_saved_them()
    {
        var context = new ApexPerformanceContext(
            new DbContextOptionsBuilder<ApexPerformanceContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options, new NoUser());

        User NewUser(string name) => new()
            { Id = Guid.NewGuid(), UserName = name, Email = name + "@example.com", Password = "" };

        var adminUser = NewUser("superadmin");
        var coachUser = NewUser("trener");
        var coach = new Coach
        {
            Id = Guid.NewGuid(), UserId = coachUser.Id, FirstName = "Tea", LastName = "Trener",
            Email = "tea@example.com", Phone = ""
        };

        Client NewClient(string firstName) => new()
        {
            Id = Guid.NewGuid(), UserId = Guid.NewGuid(), FirstName = firstName, LastName = "Horvat",
            Email = firstName.ToLower() + "@example.com", Phone = ""
        };

        var ana = NewClient("Ana");
        var ivo = NewClient("Ivo");

        context.AddRange(adminUser, coachUser, coach, ana, ivo,
            new CoachClient { CoachId = coach.Id, ClientId = ana.Id },
            new CoachClient { CoachId = coach.Id, ClientId = ivo.Id });

        var session = Guid.NewGuid();
        var anaByCoach = new Training { Name = "Upper Body", Client = ana, Date = At(9, 0), StartedAt = At(9, 0),
            EndedAt = At(10, 0), IsCompleted = true, CreatedBy = coachUser.Id };
        var anaInSession = new Training { Name = "Lower Body", Client = ana, Date = At(15, 58), StartedAt = At(15, 58),
            SessionId = session, CreatedBy = adminUser.Id };
        var ivoInSession = new Training { Name = "Lower Body", Client = ivo, Date = At(15, 58), IsCompleted = true,
            SessionId = session, CreatedBy = adminUser.Id };
        var ivoOtherDay = new Training { Name = "Lower Body", Client = ivo, Date = At(10, 0, 20), IsCompleted = true,
            CreatedBy = adminUser.Id };
        var deleted = new Training { Name = "Lower Body", Client = ivo, Date = At(12, 0), IsCompleted = true,
            CreatedBy = adminUser.Id, IsDeleted = true };

        context.Trainings.AddRange(anaByCoach, anaInSession, ivoInSession, ivoOtherDay, deleted);
        await context.SaveChangesAsync();

        // Saving sets CreatedAt to now: the times of the day, as they were saved.
        anaByCoach.CreatedAt = At(10, 1);
        anaInSession.CreatedAt = At(15, 59);
        ivoInSession.CreatedAt = At(15, 59);
        ivoOtherDay.CreatedAt = At(10, 1, 20);
        deleted.CreatedAt = At(12, 1);
        await context.SaveChangesAsync();

        var alerts = await TrainingAlertsQuery.FindAsync(context, new DateOnly(2026, 12, 21),
            PriceListService.GetCroatianTimeZone(), CancellationToken.None);

        var byId = alerts.ToDictionary(x => x.Training.Id);

        Assert.Equal(3, alerts.Count);
        Assert.Equal([TrainingAlerts.TwoTrainingsOneDay], byId[anaByCoach.Id].Reasons);
        Assert.Equal([TrainingAlerts.TwoTrainingsOneDay, TrainingAlerts.NotSavedByCoach], byId[anaInSession.Id].Reasons);
        Assert.Equal([TrainingAlerts.CompletedInSessionWithoutTimes, TrainingAlerts.NotSavedByCoach],
            byId[ivoInSession.Id].Reasons);
        Assert.Equal("superadmin", byId[ivoInSession.Id].Training.CreatorName);
        Assert.Equal("Tea Trener", byId[anaByCoach.Id].Training.CreatorName);
        Assert.Equal("Ivo Horvat", byId[ivoInSession.Id].Training.ClientName);
    }
}

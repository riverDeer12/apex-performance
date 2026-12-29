using ApexPerformance.API.Constants;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Database.Entities.Catalog;
using ApexPerformance.API.Features.Trainings;
using ApexPerformance.API.Services.Implementation;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace ApexPerformance.Tests;

/// <summary>
/// A training the staff saves takes one credit of the client (TrainingCredits), on a real SQL Server,
/// each request with its own DbContext: once a day, not on a day an approved appointment was charged,
/// never below zero, given back on delete; two saves or two deletes at once change the credits once.
/// </summary>
[Collection(nameof(RaceCollection))]
public class TrainingCreditConcurrencyTests
{
    private static readonly DateTimeOffset Day = new(2026, 12, 30, 10, 0, 0, TimeSpan.FromHours(1));

    private readonly RaceDatabase _db;

    public TrainingCreditConcurrencyTests(RaceDatabase db)
    {
        _db = db;
        Factory.RegisterTestServices(s => s.AddHttpContextAccessor());
    }

    private Guid SeedClient(int credits, string plan = ClientPlans.PrivateCoaching,
        string? appointmentStatus = null, DateTimeOffset? appointmentStart = null)
    {
        using var context = _db.Create();

        var user = User.Init($"credit-client-{Guid.NewGuid():N}", "test-password", "client@example.com");
        user.Id = Guid.NewGuid();

        var client = new Client
        {
            Id = Guid.NewGuid(), UserId = user.Id, FirstName = "Ana", LastName = "Horvat",
            Email = "ana@example.com", Phone = "", Credits = credits, Plan = plan
        };

        context.Users.Add(user);
        context.Clients.Add(client);

        if (appointmentStatus is not null)
        {
            var start = appointmentStart ?? Day.AddHours(8);
            var appointment = new Appointment
            {
                Id = Guid.NewGuid(), StartTime = start, EndTime = start.AddHours(1),
                AppointmentType = context.AppointmentTypes.Single(),
                AppointmentStatus = context.AppointmentStatuses.Single(x => x.Name == appointmentStatus),
                TimeSlot = new TimeSlot { Id = Guid.NewGuid() }, Clients = [], Coaches = []
            };
            appointment.Clients.Add(new ClientAppointment { Client = client, Appointment = appointment });
            context.Appointments.Add(appointment);
        }

        context.SaveChanges();

        return client.Id;
    }

    private DefaultHttpContext Http(Guid? trainingId = null)
    {
        var http = new DefaultHttpContext();
        http.AddTestServices(s => s
            .AddLogging()
            .AddSingleton<ICurrentUserService>(new RaceDatabase.Staff(_db.StaffUserId)));
        if (trainingId is { } id)
            http.Request.RouteValues["id"] = id.ToString();
        return http;
    }

    private async Task<TrainingResponse> Create(Guid clientId, DateTimeOffset? date = null,
        IEmailService? email = null, params IInterceptor[] interceptors)
    {
        await using var context = _db.Create(interceptors);
        var endpoint = Factory.Create<CreateTrainingEndpoint>(Http(), context,
            new RaceDatabase.Staff(_db.StaffUserId), RecordingProxy<IPersonalRecordService>.Create().Fake,
            new ClientService(context, email ?? RecordingProxy<IEmailService>.Create().Fake));

        await endpoint.HandleAsync(
            new CreateTrainingRequest(clientId, "Snaga", date ?? Day, null, false, null, false), CancellationToken.None);

        return endpoint.Response;
    }

    private async Task<DeleteTrainingResponse> Delete(Guid trainingId, params IInterceptor[] interceptors)
    {
        await using var context = _db.Create(interceptors);
        var endpoint = Factory.Create<DeleteTrainingEndpoint>(Http(trainingId), context,
            new RaceDatabase.Staff(_db.StaffUserId), RecordingProxy<IPersonalRecordService>.Create().Fake,
            new ClientService(context, RecordingProxy<IEmailService>.Create().Fake));

        await endpoint.HandleAsync(CancellationToken.None);

        return endpoint.Response;
    }

    private int Credits(Guid clientId)
    {
        using var context = _db.Create();
        return context.Clients.Where(x => x.Id == clientId).Select(x => x.Credits).Single();
    }

    private (int All, int CreditTaken) Trainings(Guid clientId)
    {
        using var context = _db.Create();
        var trainings = context.Trainings.Where(x => x.ClientId == clientId).ToList();
        return (trainings.Count, trainings.Count(x => x.CreditTaken));
    }

    /// <summary>Waits before saving a new training until the other side has decided too (or a moment passed).</summary>
    private sealed class MeetBeforeTrainingSave(Barrier barrier) : SaveChangesInterceptor
    {
        private bool _met;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var savesTraining = eventData.Context!.ChangeTracker.Entries<Training>()
                .Any(x => x.State is EntityState.Added or EntityState.Modified);

            if (savesTraining && !_met)
            {
                _met = true;
                // With the lock the other side waits for this one, so this only waits a moment.
                await Task.Run(() => barrier.SignalAndWait(TimeSpan.FromSeconds(3)), cancellationToken);
            }

            return result;
        }
    }

    private static async Task<Exception?[]> Race(params Func<Task>[] sides)
        => await Task.WhenAll(sides.Select(side => Task.Run(async () =>
        {
            try
            {
                await side();
                return (Exception?)null;
            }
            catch (Exception ex)
            {
                return ex;
            }
        })));

    [SqlServerFact]
    public async Task Training_takes_one_credit_and_says_how_many_are_left()
    {
        var clientId = SeedClient(credits: 5);

        var response = await Create(clientId);

        Assert.Equal(new TrainingCreditResponse(TrainingCreditOutcomes.Taken, 4), response.Credit);
        Assert.Equal(4, Credits(clientId));
        Assert.Equal((1, 1), Trainings(clientId));
    }

    [SqlServerTheory]
    [InlineData(BusinessStatuses.Approved)]
    [InlineData(BusinessStatuses.InProgress)]
    public async Task Training_on_the_day_of_a_charged_appointment_takes_nothing(string status)
    {
        var clientId = SeedClient(credits: 5, appointmentStatus: status);

        var response = await Create(clientId);

        Assert.Equal(new TrainingCreditResponse(TrainingCreditOutcomes.AppointmentCharged, 5), response.Credit);
        Assert.Equal(5, Credits(clientId));
    }

    [SqlServerTheory]
    [InlineData(BusinessStatuses.Pending)]
    [InlineData(BusinessStatuses.Canceled)]
    [InlineData(BusinessStatuses.Declined)]
    public async Task Appointment_not_charged_that_day_does_not_stop_the_credit(string status)
    {
        var clientId = SeedClient(credits: 5, appointmentStatus: status);

        var response = await Create(clientId);

        Assert.Equal(TrainingCreditOutcomes.Taken, response.Credit!.Outcome);
        Assert.Equal(4, Credits(clientId));
    }

    [SqlServerFact]
    public async Task Approved_appointment_on_another_day_does_not_stop_the_credit()
    {
        var clientId = SeedClient(credits: 5, appointmentStatus: BusinessStatuses.Approved,
            appointmentStart: Day.AddDays(1));

        Assert.Equal(TrainingCreditOutcomes.Taken, (await Create(clientId)).Credit!.Outcome);
        Assert.Equal(4, Credits(clientId));
    }

    [SqlServerFact]
    public async Task Second_training_of_the_day_takes_nothing_and_the_next_day_takes_again()
    {
        var clientId = SeedClient(credits: 5);

        await Create(clientId);
        var second = await Create(clientId, Day.AddHours(6));
        var nextDay = await Create(clientId, Day.AddDays(1));

        Assert.Equal(TrainingCreditOutcomes.AlreadyTakenToday, second.Credit!.Outcome);
        Assert.Equal(TrainingCreditOutcomes.Taken, nextDay.Credit!.Outcome);
        Assert.Equal(3, Credits(clientId));
        Assert.Equal((3, 2), Trainings(clientId));
    }

    [SqlServerFact]
    public async Task Client_without_credits_gets_the_training_saved_and_no_credit_taken()
    {
        var clientId = SeedClient(credits: 0);

        var response = await Create(clientId);

        Assert.Equal(new TrainingCreditResponse(TrainingCreditOutcomes.NoCredits, 0), response.Credit);
        Assert.Equal(0, Credits(clientId));
        Assert.Equal((1, 0), Trainings(clientId));
    }

    [SqlServerTheory]
    [InlineData(ClientPlans.OnlineCoaching)]
    [InlineData(ClientPlans.Membership)]
    public async Task Plans_without_credits_are_not_touched(string plan)
    {
        var clientId = SeedClient(credits: 3, plan: plan);

        var response = await Create(clientId);

        Assert.Equal(new TrainingCreditResponse(TrainingCreditOutcomes.NotUsed, null), response.Credit);
        Assert.Equal(3, Credits(clientId));
    }

    [SqlServerFact]
    public async Task Coach_own_client_profile_is_not_touched()
    {
        var clientId = SeedClient(credits: 3);
        using (var context = _db.Create())
        {
            var userId = context.Clients.Where(x => x.Id == clientId).Select(x => x.UserId).Single();
            context.Coaches.Add(new Coach
            {
                Id = Guid.NewGuid(), UserId = userId, FirstName = "Ana", LastName = "Horvat",
                Email = "ana@example.com", Phone = ""
            });
            context.SaveChanges();
        }

        Assert.Equal(TrainingCreditOutcomes.NotUsed, (await Create(clientId)).Credit!.Outcome);
        Assert.Equal(3, Credits(clientId));
    }

    [SqlServerFact]
    public async Task Taking_the_last_but_one_credit_sends_the_low_credits_email_once()
    {
        var clientId = SeedClient(credits: 2);
        var email = RecordingProxy<IEmailService>.Create();

        await Create(clientId, email: email.Fake);

        Assert.Equal(1, Credits(clientId));
        Assert.Single(email.Recorder.Calls, x => x.Method == nameof(IEmailService.SendLowCreditsAlertEmail));
    }

    [SqlServerFact]
    public async Task Deleting_the_training_gives_its_credit_back_and_one_without_a_credit_gives_nothing()
    {
        var clientId = SeedClient(credits: 5);
        var charged = await Create(clientId);
        var free = await Create(clientId, Day.AddHours(1));

        var freeDeleted = await Delete(free.Id);
        var chargedDeleted = await Delete(charged.Id);

        Assert.False(freeDeleted.CreditReturned);
        Assert.True(chargedDeleted.CreditReturned);
        Assert.Equal(5, Credits(clientId));
        Assert.Equal((0, 0), Trainings(clientId));
    }

    [SqlServerFact]
    public async Task Two_trainings_saved_at_once_take_one_credit()
    {
        var clientId = SeedClient(credits: 5);
        await Create(SeedClient(credits: 5)); // first run of the path (JIT, queries) on another client
        using var barrier = new Barrier(2);

        var errors = await Race(
            () => Create(clientId, interceptors: new MeetBeforeTrainingSave(barrier)),
            () => Create(clientId, Day.AddMinutes(5), interceptors: new MeetBeforeTrainingSave(barrier)));

        Assert.All(errors, Assert.Null);
        Assert.Equal(4, Credits(clientId));
        Assert.Equal((2, 1), Trainings(clientId));
    }

    [SqlServerFact]
    public async Task Same_training_deleted_twice_at_once_gives_the_credit_back_once()
    {
        var clientId = SeedClient(credits: 5);
        var training = await Create(clientId);
        using var barrier = new Barrier(2);

        var errors = await Race(
            () => Delete(training.Id, new MeetBeforeTrainingSave(barrier)),
            () => Delete(training.Id, new MeetBeforeTrainingSave(barrier)));

        Assert.Single(errors, e => e is null);
        Assert.Equal(5, Credits(clientId));
    }
}

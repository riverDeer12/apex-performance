using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Database.Entities.Catalog;
using ApexPerformance.API.Features.Appointments;
using ApexPerformance.API.Features.BodyMeasurements;
using ApexPerformance.API.Features.Clients;
using ApexPerformance.API.Features.Coaches;
using ApexPerformance.API.Features.FunctionalMovementScreens;
using ApexPerformance.API.Services.Interfaces;
using ApexPerformance.API.Utilities;
using FastEndpoints;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApexPerformance.Tests;

/// <summary>
/// Client records, appointments' status, body measurements and FMS are changed by the staff
/// only (the client role got these permissions in the database too), a coach only for their
/// own clients and appointments, and credits are taken and given back once.
/// </summary>
public class StaffAccessTests
{
    private static readonly string[] Staff = [UserRoles.SuperAdmin, UserRoles.Administrator, UserRoles.Coach];

    private static readonly ApexPerformanceContext NoContext = null!;

    // Creating endpoints reads FastEndpoints' services through its resolver.
    public StaffAccessTests() => Factory.RegisterTestServices(s => s.AddHttpContextAccessor());

    private static T Fake<T>() where T : class => RecordingProxy<T>.Create().Fake;

    private static BaseEndpoint Create(string name) => name switch
    {
        // Factory.Create runs Configure(); the dependencies are not used by it.
        "create client" => Factory.Create<CreateClientEndpoint>(NoContext, Fake<IUserService>(),
            Fake<IClientService>(), Fake<IEmailService>(), Fake<IAuthenticationService>(), Fake<ICurrentUserService>()),
        "update client" => Factory.Create<UpdateClientEndpoint>(NoContext, Fake<IClientService>(), Fake<IEmailService>()),
        "delete client" => Factory.Create<DeleteClientEndpoint>(NoContext),
        "send client credentials" => Factory.Create<SendClientCredentialsEndpoint>(NoContext, Fake<IEmailService>(),
            Fake<IAuthenticationService>()),
        "approve appointment" => Factory.Create<ApproveAppointmentEndpoint>(NoContext, Fake<IEmailService>(),
            Fake<IClientService>(), Fake<IAppointmentService>()),
        "decline appointment" => Factory.Create<DeclineAppointmentEndpoint>(NoContext, Fake<IEmailService>()),
        "cancel appointment" => Factory.Create<CancelAppointmentEndpoint>(NoContext, Fake<IClientService>(),
            Fake<IEmailService>(), Fake<INotificationService>()),
        "progress appointment" => Factory.Create<ProgressAppointmentEndpoint>(NoContext),
        "delete appointment" => Factory.Create<DeleteAppointmentEndpoint>(NoContext, Fake<IClientService>(),
            Fake<IBackgroundJobClient>()),
        "create body measurement" => Factory.Create<CreateBodyMeasurementEndpoint>(NoContext,
            Fake<INotificationService>()),
        "update body measurement" => Factory.Create<UpdateBodyMeasurementEndpoint>(NoContext),
        "delete body measurement" => Factory.Create<DeleteBodyMeasurementEndpoint>(NoContext),
        "create fms" => Factory.Create<CreateFunctionalMovementScreenEndpoint>(NoContext),
        "update fms" => Factory.Create<UpdateFunctionalMovementScreenEndpoint>(NoContext),
        "delete fms" => Factory.Create<DeleteFunctionalMovementScreenEndpoint>(NoContext),
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };

    [Theory]
    [InlineData("create client")]
    [InlineData("update client")]
    [InlineData("delete client")]
    [InlineData("send client credentials")]
    [InlineData("approve appointment")]
    [InlineData("decline appointment")]
    [InlineData("cancel appointment")]
    [InlineData("progress appointment")]
    [InlineData("delete appointment")]
    [InlineData("create body measurement")]
    [InlineData("update body measurement")]
    [InlineData("delete body measurement")]
    [InlineData("create fms")]
    [InlineData("update fms")]
    [InlineData("delete fms")]
    public void Changing_clients_data_is_for_staff_only(string name)
    {
        var endpoint = Create(name);

        Assert.False(endpoint.Definition.AnonymousVerbs?.Length > 0, name);
        Assert.Equal(Staff.Order(), endpoint.Definition.AllowedRoles!.Order());
        Assert.DoesNotContain(UserRoles.Client, endpoint.Definition.AllowedRoles!);
    }
    [Fact]
    public void Sending_coach_credentials_again_is_for_administrators_only()
    {
        var endpoint = Factory.Create<SendCoachCredentialsEndpoint>(NoContext, Fake<IEmailService>(),
            Fake<IAuthenticationService>());

        Assert.False(endpoint.Definition.AnonymousVerbs?.Length > 0);
        Assert.Equal(new[] { UserRoles.SuperAdmin, UserRoles.Administrator }.Order(),
            endpoint.Definition.AllowedRoles!.Order());
    }


    // Status changes and credits ----------------------------------------------------

    [Fact]
    public void Appointment_is_approved_once()
    {
        Assert.Null(AppointmentStatusChanges.ApproveError(BusinessStatuses.Pending));
        Assert.Null(AppointmentStatusChanges.ApproveError(BusinessStatuses.Declined));

        Assert.Equal(ErrorCodes.AlreadyChanged, AppointmentStatusChanges.ApproveError(BusinessStatuses.Approved));
        Assert.Equal(ErrorCodes.AlreadyChanged, AppointmentStatusChanges.ApproveError(BusinessStatuses.InProgress));
        Assert.Equal(ErrorCodes.AlreadyChanged, AppointmentStatusChanges.ApproveError(BusinessStatuses.Canceled));
    }

    [Fact]
    public void Canceled_appointment_is_not_canceled_again()
    {
        Assert.Null(AppointmentStatusChanges.CancelError(BusinessStatuses.Pending));
        Assert.Null(AppointmentStatusChanges.CancelError(BusinessStatuses.Approved));
        Assert.Null(AppointmentStatusChanges.CancelError(BusinessStatuses.InProgress));

        Assert.Equal(ErrorCodes.AlreadyChanged, AppointmentStatusChanges.CancelError(BusinessStatuses.Canceled));
        Assert.Equal(ErrorCodes.AlreadyChanged, AppointmentStatusChanges.CancelError(BusinessStatuses.Declined));
    }

    [Fact]
    public void Only_taken_credits_are_given_back()
    {
        Assert.True(AppointmentStatusChanges.RefundsCredits(BusinessStatuses.Approved));
        Assert.True(AppointmentStatusChanges.RefundsCredits(BusinessStatuses.InProgress));

        // A pending appointment was never charged.
        Assert.False(AppointmentStatusChanges.RefundsCredits(BusinessStatuses.Pending));
        Assert.False(AppointmentStatusChanges.RefundsCredits(BusinessStatuses.Declined));
        Assert.False(AppointmentStatusChanges.RefundsCredits(BusinessStatuses.Canceled));
    }

    [Fact]
    public void Decline_and_start_follow_the_status()
    {
        Assert.Null(AppointmentStatusChanges.DeclineError(BusinessStatuses.Pending));
        Assert.Null(AppointmentStatusChanges.DeclineError(BusinessStatuses.Approved));
        Assert.Equal(ErrorCodes.AlreadyChanged, AppointmentStatusChanges.DeclineError(BusinessStatuses.Declined));
        Assert.Equal(ErrorCodes.AlreadyChanged, AppointmentStatusChanges.DeclineError(BusinessStatuses.Canceled));

        Assert.Null(AppointmentStatusChanges.ProgressError(BusinessStatuses.Approved));
        Assert.Equal(ErrorCodes.AlreadyChanged, AppointmentStatusChanges.ProgressError(BusinessStatuses.Pending));
        Assert.Equal(ErrorCodes.AlreadyChanged, AppointmentStatusChanges.ProgressError(BusinessStatuses.InProgress));
    }

    // Which appointments a coach may change -------------------------------------------

    private sealed class LoggedIn(Guid userId, string role) : ICurrentUserService
    {
        public Guid UserId { get; } = userId;
        public bool LoggedUserHasRole(string requiredRole) => requiredRole == role;
    }

    private sealed record Gym(ApexPerformanceContext Context, Guid AppointmentId, Guid LeadCoachUser,
        Guid ClientsCoachUser, Guid OtherCoachUser, Guid ClientUser);

    private static Gym Seed()
    {
        var context = new ApexPerformanceContext(
            new DbContextOptionsBuilder<ApexPerformanceContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options, Fake<ICurrentUserService>());

        Coach NewCoach(string name) => new()
        {
            Id = Guid.NewGuid(), UserId = Guid.NewGuid(), FirstName = name, LastName = "Trener",
            Email = name + "@example.com", Phone = ""
        };

        var lead = NewCoach("lead");
        var clientsCoach = NewCoach("clients");
        var other = NewCoach("other");

        var client = new Client
        {
            Id = Guid.NewGuid(), UserId = Guid.NewGuid(), FirstName = "Ana", LastName = "Horvat",
            Email = "ana@example.com", Phone = ""
        };

        var appointment = new Appointment
        {
            Id = Guid.NewGuid(),
            AppointmentType = new AppointmentType { Id = Guid.NewGuid(), Name = "Personal", Description = "" },
            AppointmentStatus = new AppointmentStatus
                { Id = Guid.NewGuid(), Name = BusinessStatuses.Approved, Description = "" },
            TimeSlot = new TimeSlot { Id = Guid.NewGuid() },
            Clients = [],
            Coaches = []
        };

        appointment.Coaches.Add(new CoachAppointment { Coach = lead, Appointment = appointment });
        appointment.Clients.Add(new ClientAppointment { Client = client, Appointment = appointment });

        context.AddRange(lead, clientsCoach, other, client, appointment);
        context.CoachClients.Add(new CoachClient { Coach = clientsCoach, Client = client });
        // Without the audit of SaveChangesAsync, which needs a logged-in user.
        context.SaveChanges();

        return new Gym(context, appointment.Id, lead.UserId, clientsCoach.UserId, other.UserId, client.UserId);
    }

    [Fact]
    public async Task Coach_changes_appointments_they_lead_or_of_their_clients_only()
    {
        var gym = Seed();

        Task<bool> Can(Guid userId, string role) =>
            AppointmentAccess.CanManage(gym.Context, new LoggedIn(userId, role), gym.AppointmentId,
                CancellationToken.None);

        Assert.True(await Can(gym.LeadCoachUser, UserRoles.Coach));
        Assert.True(await Can(gym.ClientsCoachUser, UserRoles.Coach));
        Assert.True(await Can(Guid.NewGuid(), UserRoles.Administrator));

        Assert.False(await Can(gym.OtherCoachUser, UserRoles.Coach));
        // The client of the appointment changes its status through requests only.
        Assert.False(await Can(gym.ClientUser, UserRoles.Client));
    }
}

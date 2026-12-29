using ApexPerformance.API.BackgroundJobs;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Database.Entities.Catalog;
using ApexPerformance.API.Features.Appointments;
using ApexPerformance.API.Services.Implementation;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using Hangfire;
using Hangfire.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApexPerformance.Tests;

/// <summary>
/// Deleting an appointment gives back the credits its clients were charged (approved or started),
/// and tells exactly its clients, no one else. Runs the endpoint with the real ClientService against
/// an in-memory database: GetClientsByAppointmentId selected the appointment's id instead of the
/// clients' ids, so it found no clients.
/// </summary>
public class DeleteAppointmentCreditsTests
{
    // Creating endpoints reads FastEndpoints' services through its resolver.
    public DeleteAppointmentCreditsTests() => Factory.RegisterTestServices(s => s.AddHttpContextAccessor());

    private sealed record Setup(
        ApexPerformanceContext Context,
        Appointment Appointment,
        Client Ana,
        Client Ivo,
        Client Other);

    private static Client NewClient(string firstName, int credits) => new()
    {
        Id = Guid.NewGuid(), UserId = Guid.NewGuid(), FirstName = firstName, LastName = "Horvat",
        Email = $"{firstName.ToLowerInvariant()}@example.com", Phone = "", Credits = credits
    };

    private static Setup Arrange(string appointmentStatus)
    {
        var context = new ApexPerformanceContext(
            new DbContextOptionsBuilder<ApexPerformanceContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options, RecordingProxy<ICurrentUserService>.Create().Fake);

        var type = new AppointmentType { Id = Guid.NewGuid(), Name = "Group", Description = "" };
        var status = new AppointmentStatus { Id = Guid.NewGuid(), Name = appointmentStatus, Description = "" };

        Appointment NewAppointment(params Client[] clients)
        {
            var appointment = new Appointment
            {
                Id = Guid.NewGuid(), AppointmentType = type, AppointmentStatus = status,
                TimeSlot = new TimeSlot { Id = Guid.NewGuid() }, Clients = [], Coaches = []
            };
            foreach (var client in clients)
                appointment.Clients.Add(new ClientAppointment { Client = client, Appointment = appointment });
            return appointment;
        }

        var ana = NewClient("Ana", 3);
        var ivo = NewClient("Ivo", 5);
        var other = NewClient("Other", 7);

        var appointment = NewAppointment(ana, ivo);

        // Another appointment in the same state, with another client: must be left alone.
        context.AddRange(appointment, NewAppointment(other));
        // Without the audit of SaveChangesAsync, which needs a logged-in user.
        context.SaveChanges();

        return new Setup(context, appointment, ana, ivo, other);
    }

    private static async Task<(Dictionary<Guid, int> Credits, List<Guid> NotifiedClientIds, bool Deleted)>
        Delete(Setup setup)
    {
        var clientService = new ClientService(setup.Context, RecordingProxy<IEmailService>.Create().Fake);
        var (jobs, jobsRecorder) = RecordingProxy<IBackgroundJobClient>.Create();

        // The endpoint resolves the logged-in user (staff) and a logger from the request's services.
        var http = new DefaultHttpContext();
        http.AddTestServices(s => s
            .AddLogging()
            .AddSingleton<ICurrentUserService>(new RaceDatabase.Staff(Guid.NewGuid())));
        http.Request.RouteValues["id"] = setup.Appointment.Id.ToString();

        var endpoint = Factory.Create<DeleteAppointmentEndpoint>(http, setup.Context, clientService, jobs);

        await endpoint.HandleAsync(CancellationToken.None);

        var credits = await setup.Context.Clients.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Credits);

        // Enqueue goes through IBackgroundJobClient.Create(Job, IState).
        var notified = jobsRecorder.Calls
            .Where(x => x.Method == nameof(IBackgroundJobClient.Create))
            .Select(x => (Job)x.Arguments[0]!)
            .Where(job => job.Type == typeof(AppointmentDeletedJob))
            .SelectMany(job => (List<Guid>)job.Args[0])
            .ToList();

        var deleted = await setup.Context.Appointments.IgnoreQueryFilters()
            .Where(x => x.Id == setup.Appointment.Id).Select(x => x.IsDeleted).SingleAsync();

        return (credits, notified, deleted);
    }

    [Theory]
    [InlineData(BusinessStatuses.Approved)]
    [InlineData(BusinessStatuses.InProgress)]
    public async Task Charged_appointment_with_two_clients_refunds_and_notifies_exactly_those_two(string status)
    {
        var setup = Arrange(status);

        var (credits, notified, deleted) = await Delete(setup);

        Assert.True(deleted);
        Assert.Equal(4, credits[setup.Ana.Id]);
        Assert.Equal(6, credits[setup.Ivo.Id]);
        Assert.Equal(7, credits[setup.Other.Id]);
        Assert.Equal(new[] { setup.Ana.Id, setup.Ivo.Id }.Order(), notified.Order());
    }

    [Theory]
    [InlineData(BusinessStatuses.Pending)]
    [InlineData(BusinessStatuses.Declined)]
    [InlineData(BusinessStatuses.Canceled)]
    public async Task Uncharged_appointment_gives_no_credits_but_still_notifies_its_clients(string status)
    {
        var setup = Arrange(status);

        var (credits, notified, deleted) = await Delete(setup);

        Assert.True(deleted);
        Assert.Equal(3, credits[setup.Ana.Id]);
        Assert.Equal(5, credits[setup.Ivo.Id]);
        Assert.Equal(7, credits[setup.Other.Id]);
        Assert.Equal(new[] { setup.Ana.Id, setup.Ivo.Id }.Order(), notified.Order());
    }

    [Fact]
    public async Task GetClientsByAppointmentId_returns_the_appointments_clients()
    {
        var setup = Arrange(BusinessStatuses.Approved);

        var clients = await new ClientService(setup.Context, RecordingProxy<IEmailService>.Create().Fake)
            .GetClientsByAppointmentId(setup.Appointment.Id, CancellationToken.None);

        Assert.Equal(new[] { setup.Ana.Id, setup.Ivo.Id }.Order(), clients.Select(x => x.Id).Order());
    }
}

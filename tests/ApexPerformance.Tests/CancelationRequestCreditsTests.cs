using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Database.Entities.Catalog;
using ApexPerformance.API.Features.Appointments.AppointmentRequests;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApexPerformance.Tests;

/// <summary>
/// Approving a client's cancelation request gives back only credits that were taken, and
/// nothing again when the appointment is already canceled (see AppointmentStatusChanges).
/// Runs the endpoint against an in-memory database.
/// </summary>
public class CancelationRequestCreditsTests
{
    // Creating endpoints reads FastEndpoints' services through its resolver.
    public CancelationRequestCreditsTests() => Factory.RegisterTestServices(s => s.AddHttpContextAccessor());

    private static async Task<(string Status, int CreditRefunds)> ApproveCancelation(string appointmentStatus)
    {
        var context = new ApexPerformanceContext(
            new DbContextOptionsBuilder<ApexPerformanceContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options, RecordingProxy<ICurrentUserService>.Create().Fake);

        AppointmentStatus Status(string name) => new() { Id = Guid.NewGuid(), Name = name, Description = "" };

        var statuses = new[]
        {
            BusinessStatuses.Pending, BusinessStatuses.Approved, BusinessStatuses.InProgress,
            BusinessStatuses.Declined, BusinessStatuses.Canceled
        }.ToDictionary(x => x, Status);

        var client = new Client
        {
            Id = Guid.NewGuid(), UserId = Guid.NewGuid(), FirstName = "Ana", LastName = "Horvat",
            Email = "ana@example.com", Phone = ""
        };

        var appointment = new Appointment
        {
            Id = Guid.NewGuid(),
            AppointmentType = new AppointmentType { Id = Guid.NewGuid(), Name = "Personal", Description = "" },
            AppointmentStatus = statuses[appointmentStatus],
            TimeSlot = new TimeSlot { Id = Guid.NewGuid() },
            Clients = [],
            Coaches = []
        };
        appointment.Clients.Add(new ClientAppointment { Client = client, Appointment = appointment });

        var request = new AppointmentRequest
        {
            Id = Guid.NewGuid(),
            Client = client,
            Appointment = appointment,
            AppointmentRequestType = new AppointmentRequestType
                { Id = Guid.NewGuid(), Name = BusinessActions.CancelationRequest, Description = "" },
            AppointmentRequestStatus = new AppointmentRequestStatus
                { Id = Guid.NewGuid(), Name = BusinessStatuses.Pending, Description = "" },
            Comment = "Ne mogu doći."
        };

        context.AddRange(statuses.Values.Where(x => x.Name != appointmentStatus));
        context.AddRange(appointment, request);
        context.AppointmentRequestStatuses.Add(new AppointmentRequestStatus
            { Id = Guid.NewGuid(), Name = BusinessStatuses.Approved, Description = "" });
        // Without the audit of SaveChangesAsync, which needs a logged-in user.
        context.SaveChanges();

        var (clientService, recorder) = RecordingProxy<IClientService>.Create();

        var endpoint = Factory.Create<ApproveAppointmentRequestEndpoint>(
            ctx => ctx.Request.RouteValues["id"] = request.Id.ToString(), context, clientService);

        await endpoint.HandleAsync(CancellationToken.None);

        var status = await context.Appointments.Where(x => x.Id == appointment.Id)
            .Select(x => x.AppointmentStatus.Name).SingleAsync();

        return (status, recorder.Calls.Count(x => x.Method == nameof(IClientService.AddClientsCredits)));
    }

    [Theory]
    [InlineData(BusinessStatuses.Approved)]
    [InlineData(BusinessStatuses.InProgress)]
    public async Task Charged_appointment_is_canceled_and_the_credits_given_back(string status)
    {
        Assert.Equal((BusinessStatuses.Canceled, 1), await ApproveCancelation(status));
    }

    [Fact]
    public async Task Pending_appointment_is_canceled_without_credits_it_never_took()
    {
        Assert.Equal((BusinessStatuses.Canceled, 0), await ApproveCancelation(BusinessStatuses.Pending));
    }

    [Theory]
    [InlineData(BusinessStatuses.Canceled)]
    [InlineData(BusinessStatuses.Declined)]
    public async Task Already_canceled_or_declined_appointment_gives_no_credits_again(string status)
    {
        Assert.Equal((status, 0), await ApproveCancelation(status));
    }
}

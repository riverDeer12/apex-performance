using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Features.Appointments;
using ApexPerformance.API.Services.Interfaces;
using ApexPerformance.API.Utilities;
using FastEndpoints;
using Microsoft.Extensions.DependencyInjection;

namespace ApexPerformance.Tests;

/// <summary>
/// A client gets into an appointment someone else has only when the coach approves it.
/// </summary>
public class AppointmentAccessTests
{
    private static readonly string[] Staff = [UserRoles.SuperAdmin, UserRoles.Administrator, UserRoles.Coach];

    private static readonly Guid Own = Guid.NewGuid();
    private static readonly Guid Other = Guid.NewGuid();

    // Creating endpoints reads FastEndpoints' services through its resolver.
    public AppointmentAccessTests() => Factory.RegisterTestServices(s => s.AddHttpContextAccessor());

    [Fact]
    public void Approving_a_join_request_is_for_staff_only()
    {
        // Factory.Create runs Configure(); the dependencies are not used by it.
        var endpoint = Factory.Create<JoinAppointmentEndpoint>(RecordingProxy<IEmailService>.Create().Fake,
            (ApexPerformanceContext)null!, RecordingProxy<IClientService>.Create().Fake);

        Assert.False(endpoint.Definition.AnonymousVerbs?.Length > 0);
        Assert.Equal(Staff.Order(), endpoint.Definition.AllowedRoles!.Order());
        Assert.DoesNotContain(UserRoles.Client, endpoint.Definition.AllowedRoles!);
    }

    [Fact]
    public void Client_books_a_free_slot_for_themself()
    {
        Assert.Null(ClientBooking.Error([Own], Own, slotAvailable: true));
    }

    [Fact]
    public void Client_does_not_join_an_existing_appointment_without_the_coach()
    {
        // Taken slot or today: the apps send a join request instead.
        Assert.Equal(ErrorCodes.NotValid, ClientBooking.Error([Own], Own, slotAvailable: false));
    }

    [Fact]
    public void Client_books_for_no_one_else()
    {
        Assert.Equal(ErrorCodes.UnauthorizedAction, ClientBooking.Error([Other], Own, slotAvailable: true));
        Assert.Equal(ErrorCodes.UnauthorizedAction, ClientBooking.Error([Own, Other], Own, slotAvailable: true));
        Assert.Equal(ErrorCodes.UnauthorizedAction, ClientBooking.Error([Other], Own, slotAvailable: false));
        Assert.Equal(ErrorCodes.UnauthorizedAction, ClientBooking.Error([], Own, slotAvailable: true));
        // A user with the client role but no client record.
        Assert.Equal(ErrorCodes.UnauthorizedAction, ClientBooking.Error([Own], null, slotAvailable: true));
    }
}

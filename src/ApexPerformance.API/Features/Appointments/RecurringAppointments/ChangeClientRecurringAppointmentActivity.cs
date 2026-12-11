using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Appointments.RecurringAppointments;

public record ChangeClientRecurringAppointmentActivityResponse(Guid Id);

public class
    ChangeClientRecurringAppointmentActivityEndpoint : EndpointWithoutRequest<
    ChangeClientRecurringAppointmentActivityResponse>
{
    private readonly ApexPerformanceContext _context;

    public ChangeClientRecurringAppointmentActivityEndpoint(ApexPerformanceContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        // Changes data, so POST. GET only for app versions released before December 2026; remove it
        // once those are no longer in use (ApiConventionTests lists these routes).
        Verbs(Http.POST, Http.GET);
        Routes("api/recurring-appointments/{id}/activity");
        Roles(UserRoles.SuperAdmin, UserRoles.Administrator, UserRoles.Coach);
        Options(x => x.WithTags("RecurringAppointments"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var recurringAppointmentId = Route<Guid>("id", isRequired: true);

        var recurringAppointment =
            await _context.RecurringAppointments.FirstOrDefaultAsync(
                x => x.Id == recurringAppointmentId,
                cancellationToken: cancellationToken);

        if (recurringAppointment is null)
            ThrowError(ErrorCodes.NotFound);

        recurringAppointment.IsActive = !recurringAppointment.IsActive;

        var result = await _context.SaveChangesAsync(cancellationToken);

        if (result == 0)
            throw new Exception(ErrorCodes.SavingError);

        await SendAsync(new ChangeClientRecurringAppointmentActivityResponse(recurringAppointment.Id),
            cancellation: cancellationToken);
    }
}
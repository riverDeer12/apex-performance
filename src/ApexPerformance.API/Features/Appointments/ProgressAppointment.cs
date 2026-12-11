using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Features.Clients;
using ApexPerformance.API.Services.Interfaces;
using ApexPerformance.API.Utilities;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Appointments;

public record ProgressAppointmentResponse(
    Guid Id,
    bool InProgress
);

public class ProgressAppointmentEndpoint : EndpointWithoutRequest<ProgressAppointmentResponse>
{
    private readonly ApexPerformanceContext _context;

    public ProgressAppointmentEndpoint(ApexPerformanceContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        // Changes data, so POST. GET only for app versions released before December 2026; remove it
        // once those are no longer in use (ApiConventionTests lists these routes).
        Verbs(Http.POST, Http.GET);
        Routes("api/appointments/progress/{id}");
        Roles(StaffAccess.Roles);
        Permissions(UserPermissions.CanProgressAppointment);
        Options(x => x.WithTags("Appointments"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var appointmentId = Route<Guid>("id", isRequired: true);

        var appointment =
            await _context.Appointments
                .Include(appointment => appointment.AppointmentStatus)
                .FirstOrDefaultAsync(x => x.Id == appointmentId, cancellationToken: cancellationToken);

        if (appointment is null ||
            !await AppointmentAccess.CanManage(_context, Resolve<ICurrentUserService>(), appointment.Id,
                cancellationToken))
            ThrowError(ErrorCodes.NotFound);

        var statusError = AppointmentStatusChanges.ProgressError(appointment.AppointmentStatus.Name);

        if (statusError is not null)
            ThrowError(statusError);

        var appointmentStatus = await _context.AppointmentStatuses
            .FirstOrDefaultAsync(x => x.Name == nameof(BusinessStatuses.InProgress),
                cancellationToken: cancellationToken);

        if (appointmentStatus is null)
            ThrowError(ErrorCodes.NotFound);

        appointment.AppointmentStatus = appointmentStatus;

        _context.Appointments.Update(appointment);

        var result = await _context.SaveChangesAsync(cancellationToken: cancellationToken);

        if (result == 0)
            ThrowError(ErrorCodes.SavingError);

        await SendAsync(
            new ProgressAppointmentResponse(appointment.Id, true),
            cancellation: cancellationToken);
    }
}
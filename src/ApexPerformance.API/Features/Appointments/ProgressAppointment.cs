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
        // Changes data, so POST only (GET for old app versions was removed in December 2026).
        Verbs(Http.POST);
        Routes("api/appointments/progress/{id}");
        Roles(StaffAccess.Roles);
        Permissions(UserPermissions.CanProgressAppointment);
        Options(x => x.WithTags("Appointments"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var appointmentId = Route<Guid>("id", isRequired: true);

        // Under the appointment's lock and decided on what is read after it: a start saved after a
        // cancelation put "InProgress" back over "Canceled" (see AppointmentLock).
        await using var transaction = await AppointmentLock.BeginAsync(_context, appointmentId, cancellationToken);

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

        await transaction.CommitAsync(cancellationToken);

        await SendAsync(
            new ProgressAppointmentResponse(appointment.Id, true),
            cancellation: cancellationToken);
    }
}
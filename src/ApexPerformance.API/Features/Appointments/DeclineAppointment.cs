using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Features.Clients;
using ApexPerformance.API.Services;
using ApexPerformance.API.Utilities;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Appointments;

public record DeclineAppointmentResponse(
    Guid Id,
    bool IsDeclined
);

public class DeclineAppointmentEndpoint : EndpointWithoutRequest<DeclineAppointmentResponse>
{
    private readonly ApexPerformanceContext _context;
    private readonly IEmailService _emailService;

    public DeclineAppointmentEndpoint(ApexPerformanceContext context, IEmailService emailService)
    {
        _context = context;
        _emailService = emailService;
    }

    public override void Configure()
    {
        // Changes data, so POST only (GET for old app versions was removed in December 2026).
        Verbs(Http.POST);
        Routes("api/appointments/decline/{id}");
        Roles(StaffAccess.Roles);
        Permissions(UserPermissions.CanDeclineAppointment);
        Options(x => x.WithTags("Appointments"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var appointmentId = Route<Guid>("id", isRequired: true);

        // Status and credits in one transaction, under the appointment's lock, decided on what is
        // read after it (see AppointmentLock).
        await using var transaction = await AppointmentLock.BeginAsync(_context, appointmentId, cancellationToken);

        var appointment =
            await _context.Appointments
                .Include(appointment => appointment.Clients)
                .ThenInclude(clientAppointment => clientAppointment.Client)
                .Include(appointment => appointment.AppointmentType).Include(appointment => appointment.TimeSlot)
                .Include(appointment => appointment.AppointmentStatus)
                .FirstOrDefaultAsync(x => x.Id == appointmentId, cancellationToken: cancellationToken);

        if (appointment is null ||
            !await AppointmentAccess.CanManage(_context, Resolve<ICurrentUserService>(), appointment.Id,
                cancellationToken))
            ThrowError(ErrorCodes.NotFound);

        var previousStatus = appointment.AppointmentStatus.Name;

        var statusError = AppointmentStatusChanges.DeclineError(previousStatus);

        if (statusError is not null)
            ThrowError(statusError);

        var appointmentStatus = await _context.AppointmentStatuses
            .FirstOrDefaultAsync(x => x.Name == nameof(BusinessStatuses.Declined),
                cancellationToken: cancellationToken);

        if (appointmentStatus is null)
            ThrowError(ErrorCodes.NotFound);

        appointment.AppointmentStatus = appointmentStatus;

        _context.Appointments.Update(appointment);

        var result = await _context.SaveChangesAsync(cancellationToken: cancellationToken);

        if (result == 0)
            ThrowError(ErrorCodes.SavingError);

        var clients = appointment.Clients.Select(x => x.Client).ToList();

        // Declining an approved appointment gives back the credits approving took.
        if (AppointmentStatusChanges.RefundsCredits(previousStatus))
            await Resolve<IClientService>().AddClientsCredits(clients, 1, cancellationToken);

        if (transaction is not null)
            await transaction.CommitAsync(cancellationToken);

        // The email only once the change is committed.
        _emailService.SendAppointmentStatus(clients, appointment, appointment.TimeSlot);

        await SendAsync(
            new DeclineAppointmentResponse(appointment.Id, true),
            cancellation: cancellationToken);
    }
}
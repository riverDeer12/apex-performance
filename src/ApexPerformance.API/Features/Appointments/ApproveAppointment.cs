using ApexPerformance.API.BackgroundJobs;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Database.Entities.Catalog;
using ApexPerformance.API.Features.Clients;
using ApexPerformance.API.Utilities;
using ApexPerformance.API.Services;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Appointments;

public record ApproveAppointmentResponse(
    Guid Id,
    bool IsApproved
);

public class ApproveAppointmentEndpoint : EndpointWithoutRequest<ApproveAppointmentResponse>
{
    private readonly ApexPerformanceContext _context;
    private readonly IEmailService _emailService;
    private readonly IClientService _clientService;
    private readonly IAppointmentService _appointmentService;

    public ApproveAppointmentEndpoint(ApexPerformanceContext context, IEmailService emailService,
        IClientService clientService, IAppointmentService appointmentService)
    {
        _context = context;
        _emailService = emailService;
        _clientService = clientService;
        _appointmentService = appointmentService;
    }

    public override void Configure()
    {
        // Changes data, so POST only (GET for old app versions was removed in December 2026).
        Verbs(Http.POST);
        Routes("api/appointments/approve/{id}");
        Roles(StaffAccess.Roles);
        Permissions(UserPermissions.CanApproveAppointment);
        Options(x => x.WithTags("Appointments"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var appointmentId = Route<Guid>("id", isRequired: true);

        // Status and the credits it takes in one transaction, under the appointment's lock, decided on
        // what is read after it (see AppointmentLock).
        await using var transaction = await AppointmentLock.BeginAsync(_context, appointmentId, cancellationToken);

        var appointment =
            await _context.Appointments
                .Include(appointment => appointment.Clients)
                .ThenInclude(clientAppointment => clientAppointment.Client)
                .Include(appointment => appointment.AppointmentType)
                .Include(appointment => appointment.TimeSlot)
                .Include(appointment => appointment.AppointmentStatus)
                .FirstOrDefaultAsync(x => x.Id == appointmentId, cancellationToken: cancellationToken);

        if (appointment is null ||
            !await AppointmentAccess.CanManage(_context, Resolve<ICurrentUserService>(), appointment.Id,
                cancellationToken))
            ThrowError(ErrorCodes.NotFound);

        // Approving again would take the credits again (see AppointmentStatusChanges).
        var statusError = AppointmentStatusChanges.ApproveError(appointment.AppointmentStatus.Name);

        if (statusError is not null)
            ThrowError(statusError);

        appointment.AppointmentStatus = await SetNewAppointmentStatus(appointment, cancellationToken);

        _context.Appointments.Update(appointment);

        var result = await _context.SaveChangesAsync(cancellationToken: cancellationToken);

        if (result == 0)
            ThrowError(ErrorCodes.SavingError);

        var clients = appointment.Clients.Select(x => x.Client).ToList();

        // A taken time slot declines it instead: no credits then.
        var lowCreditClients = appointment.AppointmentStatus.Name == BusinessStatuses.Approved
            ? await _clientService.RemoveClientsCredits(clients, 1, cancellationToken)
            : [];

        await transaction.CommitAsync(cancellationToken);

        // The low credits notice, the reminder and the email only once the change is committed.
        _clientService.NotifyLowCredits(lowCreditClients);

        AppointmentReminderJob.Schedule(appointment.Id, appointment.AppointmentStatus.Name, appointment.StartTime,
            Logger);

        _emailService.SendAppointmentStatus(clients, appointment, appointment.TimeSlot);

        await SendAsync(
            new ApproveAppointmentResponse(appointment.Id, true),
            cancellation: cancellationToken);
    }

    private async Task<AppointmentStatus> SetNewAppointmentStatus(Appointment appointment,
        CancellationToken cancellationToken)
    {
        var approvedStatus = await _context.AppointmentStatuses
            .FirstOrDefaultAsync(x => x.Name == BusinessStatuses.Approved,
                cancellationToken: cancellationToken);

        if (approvedStatus is null)
            ThrowError(ErrorCodes.NotFound);

        var declinedStatus = await _context.AppointmentStatuses
            .FirstOrDefaultAsync(x => x.Name == BusinessStatuses.Declined,
                cancellationToken: cancellationToken);

        if (declinedStatus is null)
            ThrowError(ErrorCodes.NotFound);

        var freeTimeSlot = await _appointmentService.CheckFreeSlot(appointment.StartTime,
            appointment.TimeSlot, cancellationToken);

        return appointment.AppointmentStatus = freeTimeSlot ? approvedStatus : declinedStatus;
    }
}
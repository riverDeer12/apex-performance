using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Features.Clients;
using ApexPerformance.API.Services;
using ApexPerformance.API.Utilities;
using ApexPerformance.API.Services.Interfaces;
using ApexPerformance.API.Shared.DataTransferObjects;
using FastEndpoints;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Appointments;

public class CancelAppointmentEndpoint : EndpointWithoutRequest<StatusResponse>
{
    private readonly ApexPerformanceContext _context;
    private readonly IClientService _clientService;
    private readonly IEmailService _emailService;
    private readonly INotificationService _notificationService;

    public CancelAppointmentEndpoint(ApexPerformanceContext context, IClientService clientService,
        IEmailService emailService, INotificationService notificationService)
    {
        _context = context;
        _clientService = clientService;
        _emailService = emailService;
        _notificationService = notificationService;
    }

    public override void Configure()
    {
        // Changes data, so POST only (GET for old app versions was removed in December 2026).
        Verbs(Http.POST);
        Routes("api/appointments/cancel/{id}");
        // Clients send a cancelation request instead (see StaffAccess).
        Roles(StaffAccess.Roles);
        Permissions(UserPermissions.CanCancelAppointment);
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
                .ThenInclude(clientAppointment => clientAppointment.Client).Include(appointment => appointment.TimeSlot)
                .Include(appointment => appointment.AppointmentStatus)
                .FirstOrDefaultAsync(x => x.Id == appointmentId, cancellationToken: cancellationToken);

        if (appointment is null ||
            !await AppointmentAccess.CanManage(_context, Resolve<ICurrentUserService>(), appointment.Id,
                cancellationToken))
            ThrowError(ErrorCodes.NotFound);

        // Cancelling again gave the credits back again (see AppointmentStatusChanges).
        var previousStatus = appointment.AppointmentStatus.Name;

        var statusError = AppointmentStatusChanges.CancelError(previousStatus);

        if (statusError is not null)
            ThrowError(statusError);

        var appointmentStatus = await _context.AppointmentStatuses
            .FirstOrDefaultAsync(x => x.Name == nameof(BusinessStatuses.Canceled),
                cancellationToken: cancellationToken);

        if (appointmentStatus is null)
            ThrowError(ErrorCodes.NotFound);

        appointment.AppointmentStatus = appointmentStatus;

        _context.Appointments.Update(appointment);

        var result = await _context.SaveChangesAsync(cancellationToken: cancellationToken);

        if (result == 0)
            ThrowError(ErrorCodes.SavingError);

        var appointmentClients = appointment.Clients.Select(x => x.Client).ToList();

        // Only credits that were taken (approved or started) are given back.
        if (AppointmentStatusChanges.RefundsCredits(previousStatus))
            await _clientService.AddClientsCredits(appointmentClients, 1, cancellationToken);

        if (transaction is not null)
            await transaction.CommitAsync(cancellationToken);

        // Notifications only once the change is committed.
        var appointmentClientsIds = appointmentClients.Select(x => x.Id).ToList();
        
        BackgroundJob.Enqueue(() =>
            SendAppointmentStatusFcmNotification(appointmentClientsIds, appointment.Id));

        BackgroundJob.Enqueue(() =>
            SendAppointmentStatusEmail(appointmentClientsIds, appointment.Id));

        await SendAsync(
            new StatusResponse(appointment.Id, true),
            cancellation: cancellationToken);
    }
    
    [AutomaticRetry(Attempts = 0)]
    public async Task SendAppointmentStatusFcmNotification(List<Guid> appointmentClientsIds, Guid appointmentId)
    {
        var appointmentClients = _context.Clients.Where(x => appointmentClientsIds.Contains(x.Id)).ToList();

        var appointment = await _context.Appointments
            .Include(appointment => appointment.TimeSlot)
            .Include(appointment => appointment.AppointmentStatus)
            .SingleAsync(x => x.Id == appointmentId);

        var clientUserIds = appointmentClients.Select(x => x.UserId).ToList();

        var clientDeviceTokens = await _context.DeviceTokens
            .Where(x => clientUserIds.Contains(x.UserId))
            .Select(t => new PushRecipient(t.Token, t.Language, t.UserId))
            .ToListAsync();
        
        await _notificationService.SendLocalized(clientDeviceTokens,
            language => PushTexts.AppointmentUpdated(language, appointment.AppointmentStatus.Name),
            PushNotificationTypes.Data(PushNotificationTypes.AppointmentUpdated));
    }

    public async Task SendAppointmentStatusEmail(List<Guid> appointmentClientsIds, Guid appointmentId)
    {
        var appointmentClients = _context.Clients.Where(x => appointmentClientsIds.Contains(x.Id)).ToList();

        var appointment = await _context.Appointments
            .Include(appointment => appointment.TimeSlot)
            .Include(appointment => appointment.AppointmentStatus)
            .SingleAsync(x => x.Id == appointmentId);

        _emailService.SendAppointmentStatus(appointmentClients, appointment, appointment.TimeSlot);
    }
}
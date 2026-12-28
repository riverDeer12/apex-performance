using ApexPerformance.API.BackgroundJobs;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Database.Entities.Catalog;
using ApexPerformance.API.Features.Clients;
using ApexPerformance.API.Services.Interfaces;
using ApexPerformance.API.Shared.DataTransferObjects;
using ApexPerformance.API.Utilities;
using FastEndpoints;
using FluentValidation;
using Hangfire;
using JetBrains.Annotations;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Appointments;

[UsedImplicitly]
public record CreateAppointmentRequest(
    Guid Type,
    Guid TimeSlot,
    Guid Location,
    DateTimeOffset StartTime,
    DateTimeOffset EndTime,
    List<Guid> Clients,
    List<Guid> Coaches
);

public record AppointmentClientDto(
    Guid Id,
    string FirstName,
    string LastName
);

public class CreateAppointmentEndpoint : Endpoint<CreateAppointmentRequest, StatusResponse>
{
    private readonly ApexPerformanceContext _context;
    private readonly IAppointmentService _appointmentService;
    private readonly IEmailService _emailService;
    private readonly IClientService _clientService;
    private readonly ICurrentUserService _currentUserService;
    private readonly INotificationService _notificationService;

    public CreateAppointmentEndpoint(ApexPerformanceContext context, IAppointmentService appointmentService,
        IEmailService emailService, ICurrentUserService currentUserService, IClientService clientService,
        INotificationService notificationService)
    {
        _context = context;
        _appointmentService = appointmentService;
        _emailService = emailService;
        _currentUserService = currentUserService;
        _clientService = clientService;
        _notificationService = notificationService;
    }

    public override void Configure()
    {
        Post("api/appointments");
        Permissions(UserPermissions.CanCreateAppointment);
        Options(x => x.WithTags("Appointments"));
    }

    public override async Task HandleAsync(CreateAppointmentRequest request, CancellationToken cancellationToken)
    {
        // Demo accounts stay apart from real ones (DemoAccounts).
        if (!await DemoAccounts.CanPick(_context, _currentUserService, request.Clients, cancellationToken) ||
            !await DemoAccounts.SameSide(_context, request.Coaches, request.Clients, cancellationToken))
            ThrowError(ErrorCodes.NotValid);

        var clients = await _context.Clients
            .Where(x => request.Clients.Contains(x.Id))
            .ToListAsync(cancellationToken: cancellationToken);

        if (!_appointmentService.CheckClientsCredits(clients, cancellationToken))
            ThrowError("Client does not have any credits available.");

        var coaches = await _context.Coaches
            .Where(x => request.Coaches.Contains(x.Id))
            .ToListAsync(cancellationToken: cancellationToken);

        var appointmentType = await _context.AppointmentTypes
            .SingleAsync(x => x.Id == request.Type,
                cancellationToken: cancellationToken);

        var timeSlot =
            await _context.TimeSlots
                .SingleAsync(x => x.Id == request.TimeSlot,
                    cancellationToken: cancellationToken);

        var slotAvailable = await CheckValidity(request.StartTime, timeSlot, cancellationToken);

        if (_currentUserService.LoggedUserHasRole(UserRoles.Client))
        {
            var ownClientId = await _context.Clients
                .Where(x => x.UserId == _currentUserService.UserId)
                .Select(x => (Guid?)x.Id)
                .FirstOrDefaultAsync(cancellationToken);

            var bookingError = ClientBooking.Error(request.Clients, ownClientId, slotAvailable);

            if (bookingError is not null)
                ThrowError(bookingError);
        }

        if (!slotAvailable)
        {
            var existingAppointment = await UpdateExistingAppointment(request, cancellationToken, timeSlot, clients);

            await SendAsync(
                new StatusResponse(existingAppointment.Id, true),
                cancellation: cancellationToken);
            return;
        }

        var appointment =
            await CreateNewAppointment(request, cancellationToken, appointmentType, timeSlot, clients, coaches);

        BackgroundJob.Enqueue(() =>
            SendFcmNotifications(request.Coaches, request.Clients, appointment.Id, timeSlot.Id));

        await SendAsync(
            new StatusResponse(appointment.Id, true),
            cancellation: cancellationToken);
    }

    private async Task<Appointment> CreateNewAppointment(CreateAppointmentRequest request,
        CancellationToken cancellationToken,
        AppointmentType appointmentType, TimeSlot timeSlot, List<Client> clients, List<Coach> coaches)
    {
        var appointment = new Appointment
        {
            AppointmentType = appointmentType,
            AppointmentStatus = await GetAppointmentStatus(cancellationToken),
            TimeSlot = timeSlot,
            StartTime = request.StartTime.UtcDateTime,
            EndTime = request.EndTime.UtcDateTime
        };

        _context.Appointments.Add(appointment);

        var result = await _context.SaveChangesAsync(cancellationToken);

        if (result == 0)
            ThrowError(ErrorCodes.SavingError);

        await _appointmentService.UpdateClients(clients, appointment, cancellationToken);

        await _appointmentService.UpdateCoaches(coaches, appointment, cancellationToken);

        if (appointment.AppointmentStatus.Name == BusinessStatuses.Approved)
            _clientService.NotifyLowCredits(await _clientService.RemoveClientsCredits(clients, 1, cancellationToken));

        AppointmentReminderJob.Schedule(appointment.Id, appointment.AppointmentStatus.Name, appointment.StartTime,
            Logger);

        return appointment;
    }

    private async Task<Appointment> UpdateExistingAppointment(CreateAppointmentRequest request,
        CancellationToken cancellationToken,
        TimeSlot timeSlot, List<Client> requestClients)
    {
        var existingAppointment = await _context.Appointments
            .Include(x => x.Clients)
            .Include(x => x.AppointmentStatus)
            .FirstOrDefaultAsync(x =>
                    x.TimeSlotId == timeSlot.Id &&
                    x.StartTime.Date == request.StartTime.Date,
                cancellationToken: cancellationToken);

        if (existingAppointment is null)
            ThrowError(ErrorCodes.NotFound);

        var existingClientIds = existingAppointment.Clients
            .Select(x => x.ClientId)
            .ToList();

        // Clients already on the appointment are skipped
        // so they are not added or charged twice.
        var newClients = requestClients
            .Where(x => !existingClientIds.Contains(x.Id))
            .ToList();

        if (newClients.Count is 0)
            return existingAppointment;

        foreach (var client in newClients)
        {
            var clientAppointment = new ClientAppointment
            {
                ClientId = client.Id,
                Client = client,
                AppointmentId = existingAppointment.Id,
                Appointment = existingAppointment
            };

            existingAppointment.Clients.Add(clientAppointment);
        }

        _context.Appointments.Update(existingAppointment);

        var result = await _context.SaveChangesAsync(cancellationToken);

        if (result == 0)
            ThrowError(ErrorCodes.SavingError);

        var lowCreditClients = await _clientService.RemoveClientsCredits(newClients, 1, cancellationToken);

        _clientService.NotifyLowCredits(lowCreditClients);

        // Usually already scheduled; the reminder goes to all clients the appointment has then.
        AppointmentReminderJob.Schedule(existingAppointment.Id, existingAppointment.AppointmentStatus.Name,
            existingAppointment.StartTime, Logger);

        var newClientIds = newClients.Select(x => x.Id).ToList();

        // Only the staff get here (clients join through a join request, see ClientBooking).
        // A coach (or administrator) adding a client to an existing appointment needs
        // no approval, so instead of a request only the clients are notified.
        BackgroundJob.Enqueue(() =>
            SendAddedToAppointmentNotifications(existingClientIds, newClientIds, existingAppointment.Id));

        return existingAppointment;
    }

    public async Task SendAddedToAppointmentNotifications(List<Guid> existingClientIds, List<Guid> newClientIds,
        Guid appointmentId)
    {
        var appointment =
            await _context.Appointments
                .Include(appointment => appointment.AppointmentStatus)
                .Include(appointment => appointment.TimeSlot)
                .SingleAsync(x => x.Id == appointmentId);

        var existingClients = await _context.Clients
            .Where(x => existingClientIds.Contains(x.Id))
            .ToListAsync();

        var newClients = await _context.Clients
            .Where(x => newClientIds.Contains(x.Id))
            .ToListAsync();

        _emailService.SendAppointmentStatus(newClients, appointment, appointment.TimeSlot);

        foreach (var newClient in newClients)
            _emailService.SendJoinedAppointmentEmail(appointment, existingClients, newClient);

        var newClientUserIds = newClients.Select(x => x.UserId).ToList();

        var newClientDeviceTokens = await _context.DeviceTokens
            .Where(x => newClientUserIds.Contains(x.UserId))
            .Select(t => new PushRecipient(t.Token, t.Language, t.UserId))
            .ToListAsync();

        await _notificationService.SendLocalized(newClientDeviceTokens,
            language => PushTexts.AppointmentUpdated(language, appointment.AppointmentStatus.Name),
            PushNotificationTypes.Data(PushNotificationTypes.AppointmentUpdated));
    }

    public async Task SendEmailNotifications(List<Guid> coachesIds, List<Guid> clientsIds, Guid appointmentId,
        Guid timeSlotId)
    {
        var appointment =
            await _context.Appointments
                .Include(appointment => appointment.AppointmentStatus)
                .SingleAsync(x => x.Id == appointmentId);

        var clients = await _context.Clients
            .Where(x => clientsIds.Contains(x.Id))
            .ToListAsync();

        var coaches = await _context.Coaches
            .Where(x => coachesIds.Contains(x.Id))
            .ToListAsync();
        
        var timeSlot =
            await _context.TimeSlots
                .SingleAsync(x => x.Id == timeSlotId);
        
        _emailService.SendAppointmentRequestEmail(coaches, clients, appointment, timeSlot);

        _emailService.SendAppointmentStatus(clients, appointment, timeSlot);
    }

    [AutomaticRetry(Attempts = 0)]
    public async Task SendFcmNotifications(List<Guid> coachesIds, List<Guid> clientsIds, Guid appointmentId,
        Guid timeSlotId)
    {
        var appointment =
            await _context.Appointments
                .Include(appointment => appointment.AppointmentStatus)
                .SingleAsync(x => x.Id == appointmentId);

        var clients = await _context.Clients
            .Where(x => clientsIds.Contains(x.Id))
            .ToListAsync();

        var coaches = await _context.Coaches
            .Where(x => coachesIds.Contains(x.Id))
            .ToListAsync();

        var coachUserIds = coaches.Select(x => x.UserId).ToList();

        var clientUserIds = clients.Select(x => x.UserId).ToList();

        var clientDeviceTokens = await _context.DeviceTokens
            .Where(x => clientUserIds.Contains(x.UserId))
            .Select(t => new PushRecipient(t.Token, t.Language, t.UserId))
            .ToListAsync();

        var coachDeviceTokens = await _context.DeviceTokens
            .Where(x => coachUserIds.Contains(x.UserId))
            .Select(t => new PushRecipient(t.Token, t.Language, t.UserId))
            .ToListAsync();

        await _notificationService.SendLocalized(coachDeviceTokens, PushTexts.AppointmentRequested,
            PushNotificationTypes.Data(PushNotificationTypes.AppointmentUpdated));

        await _notificationService.SendLocalized(clientDeviceTokens,
            language => PushTexts.AppointmentUpdated(language, appointment.AppointmentStatus.Name),
            PushNotificationTypes.Data(PushNotificationTypes.AppointmentUpdated));
    }
    
    private async Task<bool> CheckValidity(DateTimeOffset requestStartTime, TimeSlot timeSlot,
        CancellationToken cancellationToken)
    {
        var today = DateTime.Now.Date;

        var requestedDay = requestStartTime.Date;

        if (today == requestedDay && _currentUserService.LoggedUserHasRole(UserRoles.Client))
            return false;

        if (!await _appointmentService.CheckFreeSlot(requestStartTime, timeSlot, cancellationToken))
            return false;

        return true;
    }

    private async Task<AppointmentStatus> GetAppointmentStatus(CancellationToken cancellationToken)
    {
        var pendingStatus =
            await _context.AppointmentStatuses
                .FirstOrDefaultAsync(x => x.Name == nameof(BusinessStatuses.Pending),
                    cancellationToken: cancellationToken);

        if (pendingStatus is null)
            ThrowError("Pending Status not found.");

        var approvedStatus =
            await _context.AppointmentStatuses
                .FirstOrDefaultAsync(x => x.Name == nameof(BusinessStatuses.Approved),
                    cancellationToken: cancellationToken);

        if (approvedStatus is null)
            ThrowError("Approved Status not found.");

        return _currentUserService.LoggedUserHasRole(UserRoles.Client) ? pendingStatus : approvedStatus;
    }
}

public sealed class CreateAppointmentValidator : Validator<CreateAppointmentRequest>
{
    public CreateAppointmentValidator()
    {
        RuleFor(x => x.Type)
            .NotEmpty().WithMessage(ErrorCodes.Required)
            .MustAsync((id, cancellationToken)
                =>
            {
                var db = Resolve<ApexPerformanceContext>();

                return db.AppointmentTypes.AnyAsync(appointmentType => appointmentType.Id == id, cancellationToken);
            })
            .WithMessage(ErrorCodes.NotFound);

        RuleFor(x => x.TimeSlot)
            .NotEmpty().WithMessage(ErrorCodes.Required)
            .MustAsync((id, cancellationToken)
                =>
            {
                var db = Resolve<ApexPerformanceContext>();

                return db.TimeSlots.AnyAsync(appointmentType => appointmentType.Id == id, cancellationToken);
            })
            .WithMessage(ErrorCodes.NotFound);

        RuleFor(x => x.Clients)
            .NotEmpty().WithMessage(ErrorCodes.Required)
            .Must(list => list.Distinct().Count() == list.Count)
            .WithMessage(ErrorCodes.DuplicatesNotAllowed)
            .MustAsync(async (clientIds, cancellationToken) =>
            {
                var db = Resolve<ApexPerformanceContext>();
                var numberOfClients = await db.Clients
                    .Where(client => clientIds.Contains(client.Id))
                    .CountAsync(cancellationToken);

                return numberOfClients == clientIds.Count;
            })
            .WithMessage(ErrorCodes.NotFound);

        RuleFor(x => x.Coaches)
            .NotEmpty().WithMessage(ErrorCodes.Required)
            .Must(list => list.Distinct().Count() == list.Count)
            .WithMessage(ErrorCodes.DuplicatesNotAllowed)
            .MustAsync(async (coachIds, cancellationToken) =>
            {
                var db = Resolve<ApexPerformanceContext>();
                var numberOfCoaches = await db.Coaches
                    .Where(coach => coachIds.Contains(coach.Id))
                    .CountAsync(cancellationToken);

                return numberOfCoaches == coachIds.Count;
            })
            .WithMessage(ErrorCodes.NotFound);
    }
}
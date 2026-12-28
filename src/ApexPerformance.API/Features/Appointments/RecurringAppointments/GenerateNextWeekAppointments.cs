using ApexPerformance.API.BackgroundJobs;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Database.Entities.Catalog;
using ApexPerformance.API.Services;
using ApexPerformance.API.Services.Interfaces;
using ApexPerformance.API.Shared.Extensions;
using FastEndpoints;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Appointments.RecurringAppointments;

public class GenerateNextWeekAppointmentsEndpoint : EndpointWithoutRequest<int>
{
    private readonly ApexPerformanceContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly IAppointmentService _appointmentService;
    private readonly IClientService _clientService;
    private readonly IEmailService _emailService;
    private readonly INotificationService _notificationService;

    public GenerateNextWeekAppointmentsEndpoint(ApexPerformanceContext context, ICurrentUserService currentUserService,
        IAppointmentService appointmentService, IEmailService emailService, IClientService clientService,
        INotificationService notificationService)
    {
        _context = context;
        _currentUserService = currentUserService;
        _appointmentService = appointmentService;
        _emailService = emailService;
        _clientService = clientService;
        _notificationService = notificationService;
    }

    public override void Configure()
    {
        // Changes data, so POST only (GET for old app versions was removed in December 2026).
        Verbs(Http.POST);
        Routes("api/recurring-appointments/generate-next-week");
        Roles(UserRoles.Coach);
        Options(x => x.WithTags("RecurringAppointments"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var coach =
            await _context.Coaches
                .FirstOrDefaultAsync(x => x.UserId == _currentUserService.UserId,
                    cancellationToken: cancellationToken);

        if (coach is null)
            ThrowError(ErrorCodes.NotFound);

        var coachRecurringAppointments =
            await NextWeekPlan.RecurringAppointmentsOf(_context, coach.Id, cancellationToken);

        if (coachRecurringAppointments.Count is 0)
        {
            await SendAsync(StatusCodes.Status204NoContent, cancellation: cancellationToken);
            return;
        }

        var approvedStatus =
            await _context.AppointmentStatuses.FirstOrDefaultAsync(x => x.Name == BusinessStatuses.Approved,
                cancellationToken: cancellationToken);

        if (approvedStatus is null)
            ThrowError(ErrorCodes.NotFound);

        // The same plan the coach saw in the preview (NextWeekPlan).
        var plan = await NextWeekPlan.BuildAsync(coachRecurringAppointments,
            (start, recurring) => _appointmentService.CheckFreeSlot(start, recurring.TimeSlot, cancellationToken));

        // Skipped clients get the usual no-credits email and push.
        _appointmentService.CheckClientsCredits(
            plan.SelectMany(x => x.WithoutCredits).DistinctBy(x => x.Id).ToList(), cancellationToken);

        var nextWeekAppointments = plan
            .Where(x => x.Skipped is null)
            .Select(x => CreateAppointment(x, approvedStatus))
            .ToList();

        var removeCreditClients = nextWeekAppointments.SelectMany(x => x.Clients.Select(y => y.Client)).ToList();

        if (nextWeekAppointments.Count is 0)
        {
            await SendAsync(StatusCodes.Status204NoContent, cancellation: cancellationToken);
            return;
        }

        _context.Appointments.AddRange(nextWeekAppointments);

        var result = await _context.SaveChangesAsync(cancellationToken);

        if (result == 0)
            ThrowError(ErrorCodes.SavingError);

        var lowCreditClients = await _clientService.RemoveClientsCredits(removeCreditClients, 1, cancellationToken);

        _clientService.NotifyLowCredits(lowCreditClients);

        foreach (var appointment in nextWeekAppointments)
            AppointmentReminderJob.Schedule(appointment.Id, BusinessStatuses.Approved, appointment.StartTime, Logger);

        // Only the clients who got an appointment: one skipped for lack of credits got the no-credits email.
        var emailClients = removeCreditClients.DistinctBy(x => x.Id).ToList();

        var nextWeekAppointmentsIds = nextWeekAppointments.Select(x => x.Id).ToList();
        
        BackgroundJob.Enqueue(() =>
            SendNextWeekFcmNotifications(emailClients.Select(x => x.Id).ToList(), nextWeekAppointmentsIds));

        BackgroundJob.Enqueue(() =>
            SendNextWeekNotificationEmails(emailClients.Select(x => x.Id).ToList(), nextWeekAppointmentsIds));

        await SendAsync(StatusCodes.Status201Created, cancellation: cancellationToken);
    }
    
    [AutomaticRetry(Attempts = 0)]
    public async Task SendNextWeekFcmNotifications(List<Guid> clientIds,
        List<Guid> nextWeekAppointmentsIds)
    {
        var nextWeekAppointments = await _context.Appointments
            .Where(appointment => nextWeekAppointmentsIds.Contains(appointment.Id))
            .Include(appointment => appointment.TimeSlot)
            .Include(appointment => appointment.Coaches)
            .ThenInclude(appointment => appointment.Coach)
            .Include(appointment => appointment.AppointmentType).Include(appointment => appointment.Clients)
            .ToListAsync();

        var clients = await _context.Clients.Where(x => clientIds.Contains(x.Id)).ToListAsync();

        var clientUserIds = clients.Select(x => x.UserId).ToList();

        var deviceTokens = await _context.DeviceTokens
            .Where(x => clientUserIds.Contains(x.UserId))
            .ToListAsync();

        foreach (var client in clients)
        {
            var clientAppointments = nextWeekAppointments
                .Where(appointment => appointment.Clients.Any(c => c.ClientId == client.Id))
                .ToList();

            if (clientAppointments.Count is 0) continue;

            var clientDeviceTokens = deviceTokens
                .Where(t => t.UserId == client.UserId)
                .Select(t => new PushRecipient(t.Token, t.Language, t.UserId))
                .ToList();

            if (clientDeviceTokens.Count is 0) continue;

            await _notificationService.SendLocalized(clientDeviceTokens,
                language => PushTexts.WeeklySchedule(language, clientAppointments),
                PushNotificationTypes.Data(PushNotificationTypes.AppointmentUpdated));
        }
    }

    public void SendNextWeekNotificationEmails(List<Guid> emailClientIds,
        List<Guid> nextWeekAppointmentsIds)
    {
        var nextWeekAppointments = _context.Appointments
            .Where(appointment => nextWeekAppointmentsIds.Contains(appointment.Id))
            .Include(appointment => appointment.TimeSlot)
            .Include(appointment => appointment.Coaches)
            .ThenInclude(appointment => appointment.Coach)
            .Include(appointment => appointment.AppointmentType).Include(appointment => appointment.Clients)
            .ToList();

        var emailClients = _context.Clients.Where(x => emailClientIds.Contains(x.Id)).ToList();

        foreach (var emailClient in emailClients)
        {
            var emailClientAppointments = nextWeekAppointments
                .Where(appointment => appointment.Clients.Any(c => c.ClientId == emailClient.Id))
                .ToList();

            var emailBody = PrepareEmailBody(emailClientAppointments);

            if (!string.IsNullOrEmpty(emailBody))
                _emailService.SendWeekAppointmentsSchedule(emailClient, emailBody);
        }
    }

    private string PrepareEmailBody(List<Appointment> clientAppointments)
    {
        var emailBody = new List<string>();

        foreach (var appointment in clientAppointments)
        {
            var day = Enum.GetName(typeof(DayOfWeek), appointment.TimeSlot.Day);

            var appointmentTime = $"{appointment.TimeSlot.StartTime} - {appointment.TimeSlot.EndTime}";

            var coach = appointment.Coaches.First().Coach.FullName;

            var type = appointment.AppointmentType.Name;

            var appointmentStrings = $"{day}, {appointmentTime} - {type} - {coach}";

            emailBody.Add(appointmentStrings);
        }

        return string.Join("<br/>", emailBody);
    }

    /// <summary>Next week's appointment of a planned recurring appointment, with the clients who have credits.</summary>
    private static Appointment CreateAppointment(NextWeekPlan.Item item, AppointmentStatus status)
    {
        var recurring = item.Recurring;

        var newAppointment = new Appointment
        {
            AppointmentStatus = status,
            AppointmentType = recurring.AppointmentType,
            TimeSlot = recurring.TimeSlot,
            StartTime = item.StartTime,
            EndTime = item.EndTime
        };

        var clients = item.Clients;

        var coaches = new List<Coach> { recurring.Coach };

        newAppointment.Clients = clients
            .Select(client => new ClientAppointment
            {
                ClientId = client.Id,
                Client = client,
                Appointment = newAppointment
            })
            .ToList();

        newAppointment.Coaches = coaches
            .Select(coach => new CoachAppointment
            {
                CoachId = coach.Id,
                Coach = coach,
                Appointment = newAppointment
            })
            .ToList();

        return newAppointment;
    }
}
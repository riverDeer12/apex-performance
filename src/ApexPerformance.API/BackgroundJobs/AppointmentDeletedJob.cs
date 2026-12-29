using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Services.Interfaces;
using ApexPerformance.API.Utilities;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.BackgroundJobs;

/// <summary>
/// Tells the clients of a deleted appointment (DELETE api/appointments/{id}) that it is off: the
/// same push and email as a canceled appointment. For them a deleted appointment is a canceled one.
/// Enqueued only after the deletion (and any credit refund) is committed.
/// </summary>
public class AppointmentDeletedJob
{
    private readonly ApexPerformanceContext _context;
    private readonly INotificationService _notificationService;
    private readonly IEmailService _emailService;

    public AppointmentDeletedJob(ApexPerformanceContext context, INotificationService notificationService,
        IEmailService emailService)
    {
        _context = context;
        _notificationService = notificationService;
        _emailService = emailService;
    }

    [AutomaticRetry(Attempts = 0)]
    public async Task Run(List<Guid> clientIds, Guid appointmentId)
    {
        if (clientIds.Count == 0) return;

        // Deleted, so hidden by the query filter.
        var appointment = await _context.Appointments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(x => x.TimeSlot)
            .SingleAsync(x => x.Id == appointmentId);

        var canceled = await _context.AppointmentStatuses
            .AsNoTracking()
            .SingleAsync(x => x.Name == BusinessStatuses.Canceled);

        // Only for the texts below (not tracked, never saved): the appointment keeps its last status.
        appointment.AppointmentStatus = canceled;

        var clients = await _context.Clients.Where(x => clientIds.Contains(x.Id)).ToListAsync();
        var clientUserIds = clients.Select(x => x.UserId).ToList();

        var deviceTokens = await _context.DeviceTokens
            .Where(x => clientUserIds.Contains(x.UserId))
            .Select(x => new PushRecipient(x.Token, x.Language, x.UserId))
            .ToListAsync();

        await _notificationService.SendLocalized(deviceTokens,
            language => PushTexts.AppointmentUpdated(language, BusinessStatuses.Canceled),
            PushNotificationTypes.Data(PushNotificationTypes.AppointmentUpdated));

        _emailService.SendAppointmentStatus(clients, appointment, appointment.TimeSlot);
    }
}

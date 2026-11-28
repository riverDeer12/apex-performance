using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Services.Interfaces;
using ApexPerformance.API.Utilities;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.BackgroundJobs;

/// <summary>
/// Push to the client's devices, and the app's notifications list, next to
/// the low credits and no credits emails: "Paket uskoro istječe" with one
/// training left, "Paket je istekao" with none.
/// </summary>
public class PackageReminderJob
{
    private readonly ApexPerformanceContext _context;
    private readonly INotificationService _notificationService;

    public PackageReminderJob(ApexPerformanceContext context, INotificationService notificationService)
    {
        _context = context;
        _notificationService = notificationService;
    }

    /// <summary>
    /// <paramref name="credits"/> are the client's credits the email was sent
    /// for, no push when they don't call for a reminder.
    /// </summary>
    public static void Enqueue(Guid clientUserId, int credits, bool onlyIfNew = false)
    {
        if (PackageReminder.ReminderCredits(credits) is not { } reminderCredits) return;

        BackgroundJob.Enqueue<PackageReminderJob>(job => job.Run(clientUserId, reminderCredits, onlyIfNew));
    }

    [AutomaticRetry(Attempts = 0)]
    public async Task Run(Guid clientUserId, int credits, bool onlyIfNew)
    {
        if (onlyIfNew)
        {
            var lastData = await _context.UserNotifications
                .Where(x => x.UserId == clientUserId && x.Type == PushNotificationTypes.PackageReminder)
                .OrderByDescending(x => x.CreatedAt)
                .Select(x => x.Data)
                .FirstOrDefaultAsync();

            if (!PackageReminder.ShouldSend(credits, onlyIfNew, lastData)) return;
        }

        var deviceTokens = await _context.DeviceTokens
            .Where(x => x.UserId == clientUserId)
            .Select(x => new PushRecipient(x.Token, x.Language, x.UserId))
            .ToListAsync();

        if (deviceTokens.Count == 0) return;

        await _notificationService.SendLocalized(deviceTokens,
            language => PushTexts.PackageReminder(language, credits),
            PackageReminder.Data(credits));
    }
}

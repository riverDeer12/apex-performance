using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Services.Implementation;
using ApexPerformance.API.Utilities;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Trainings;

/// <summary>What saving a training did to the client's credits (TrainingResponse.Credit).</summary>
public static class TrainingCreditOutcomes
{
    /// <summary>One credit taken for this training.</summary>
    public const string Taken = nameof(Taken);

    /// <summary>An appointment of the client that day was approved, so its credit is already taken.</summary>
    public const string AppointmentCharged = nameof(AppointmentCharged);

    /// <summary>Another training of the client that day already took a credit.</summary>
    public const string AlreadyTakenToday = nameof(AlreadyTakenToday);

    /// <summary>The client has no credits left: the training is saved, no credit taken (never below zero).</summary>
    public const string NoCredits = nameof(NoCredits);

    /// <summary>The client doesn't use credits (online coaching, membership, a coach's own client profile).</summary>
    public const string NotUsed = nameof(NotUsed);
}

/// <summary>Outcome (TrainingCreditOutcomes) and the client's credits after it (null when credits aren't used).</summary>
public record TrainingCreditResponse(string Outcome, int? CreditsLeft);

/// <summary>
/// A training the staff saves for a client with individual trainings takes one credit, so the coach
/// doesn't have to lower the credits by hand after entering it (asked for by the coaches, 29.12.2026).
/// At most one credit a day (Croatian time) for a client: not when an approved or started appointment
/// of the client that day already took it, nor when another training that day did. Deleting the
/// training gives its credit back. Taken under the client's lock, in the training's transaction.
/// </summary>
public static class TrainingCredits
{
    public static string Decide(string plan, bool isCoachProfile, int credits, bool appointmentChargedThatDay,
        bool creditTakenThatDay)
    {
        if (plan != ClientPlans.PrivateCoaching || isCoachProfile)
            return TrainingCreditOutcomes.NotUsed;

        if (appointmentChargedThatDay)
            return TrainingCreditOutcomes.AppointmentCharged;

        if (creditTakenThatDay)
            return TrainingCreditOutcomes.AlreadyTakenToday;

        return credits > 0 ? TrainingCreditOutcomes.Taken : TrainingCreditOutcomes.NoCredits;
    }

    /// <summary>The Croatian day the moment falls on, as a range [From, To).</summary>
    public static (DateTimeOffset From, DateTimeOffset To) Day(DateTimeOffset moment, TimeZoneInfo timeZone)
    {
        var start = TimeZoneInfo.ConvertTime(moment, timeZone).Date;
        var next = start.AddDays(1);

        return (new DateTimeOffset(start, timeZone.GetUtcOffset(start)),
            new DateTimeOffset(next, timeZone.GetUtcOffset(next)));
    }

    /// <summary>Decides for a training of the client on that date. Call it holding the client's lock.</summary>
    public static async Task<string> DecideAsync(ApexPerformanceContext context, Client client, DateTimeOffset date,
        CancellationToken cancellationToken)
    {
        if (client.Plan != ClientPlans.PrivateCoaching)
            return TrainingCreditOutcomes.NotUsed;

        var isCoachProfile = await context.Coaches.AnyAsync(x => x.UserId == client.UserId, cancellationToken);

        var (from, to) = Day(date, PriceListService.GetCroatianTimeZone());

        var appointmentCharged = await context.ClientAppointments
            .AnyAsync(x => x.ClientId == client.Id &&
                           x.Appointment.StartTime >= from && x.Appointment.StartTime < to &&
                           !x.Appointment.IsDeleted &&
                           (x.Appointment.AppointmentStatus.Name == BusinessStatuses.Approved ||
                            x.Appointment.AppointmentStatus.Name == BusinessStatuses.InProgress),
                cancellationToken);

        var creditTaken = await context.Trainings
            .AnyAsync(x => x.ClientId == client.Id && x.CreditTaken && x.Date >= from && x.Date < to,
                cancellationToken);

        // What the database has now, not when the client was loaded (see ClientService.ChangeCredits).
        var credits = context.Database.IsRelational()
            ? await context.Clients.AsNoTracking().Where(x => x.Id == client.Id).Select(x => x.Credits)
                .FirstAsync(cancellationToken)
            : client.Credits;

        return Decide(client.Plan, isCoachProfile, credits, appointmentCharged, creditTaken);
    }
}

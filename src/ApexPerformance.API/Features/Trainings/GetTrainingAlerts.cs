using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Services.Implementation;
using ApexPerformance.API.Utilities;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Trainings;

// Day in Croatian time, today if not given.
public record GetTrainingAlertsRequest(DateOnly? Day);

public record TrainingAlertResponse(
    Guid Id,
    Guid ClientId,
    string Client,
    string Name,
    Guid? SessionId,
    DateTimeOffset Date,
    DateTimeOffset? StartedAt,
    DateTimeOffset? EndedAt,
    bool IsCompleted,
    DateTimeOffset CreatedAt,
    string CreatedBy,
    List<string> Reasons,
    List<string> ReasonTexts);

public record GetTrainingAlertsResponse(DateOnly Day, List<TrainingAlertResponse> Trainings);

/// <summary>
/// Trainings of a day that may have been saved by mistake (TrainingAlerts), the same list the
/// daily alert email sends. Only lists them: whether one is deleted is decided by a person.
/// </summary>
public class GetTrainingAlertsEndpoint : Endpoint<GetTrainingAlertsRequest, GetTrainingAlertsResponse>
{
    private readonly ApexPerformanceContext _context;

    public GetTrainingAlertsEndpoint(ApexPerformanceContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Get("api/training-alerts");
        Roles(UserRoles.SuperAdmin, UserRoles.Administrator);
        Options(x => x.WithTags("Trainings"));
    }

    public override async Task HandleAsync(GetTrainingAlertsRequest request, CancellationToken cancellationToken)
    {
        var timeZone = PriceListService.GetCroatianTimeZone();
        var day = request.Day ?? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, timeZone).DateTime);

        var alerts = await TrainingAlertsQuery.FindAsync(_context, day, timeZone, cancellationToken);

        await SendAsync(new GetTrainingAlertsResponse(day, alerts.Select(TrainingAlertsQuery.ToResponse).ToList()),
            cancellation: cancellationToken);
    }
}

public static class TrainingAlertsQuery
{
    public static async Task<List<TrainingAlerts.Alert>> FindAsync(ApexPerformanceContext context, DateOnly day,
        TimeZoneInfo timeZone, CancellationToken cancellationToken)
    {
        // A day wider on both sides, the exact day is cut in TrainingAlerts.
        var start = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddDays(-1);
        var end = start.AddDays(3);

        var rows = await context.Trainings
            .AsNoTracking()
            .Where(x => (x.StartedAt ?? x.Date) >= start && (x.StartedAt ?? x.Date) < end ||
                        x.CreatedAt >= start && x.CreatedAt < end)
            .Select(Row)
            .ToListAsync(cancellationToken);

        // The other trainings of their sessions, which may be of another day.
        var sessionIds = rows.Where(x => x.SessionId != null).Select(x => x.SessionId!.Value).Distinct().ToList();
        var known = rows.Select(x => x.Id).ToHashSet();

        if (sessionIds.Count > 0)
        {
            var others = await context.Trainings
                .AsNoTracking()
                .Where(x => x.SessionId != null && sessionIds.Contains(x.SessionId.Value))
                .Select(Row)
                .ToListAsync(cancellationToken);

            rows.AddRange(others.Where(x => !known.Contains(x.Id)));
        }

        if (rows.Count == 0)
            return [];

        var creatorIds = rows.Select(x => x.CreatedBy).Distinct().ToList();
        var clientIds = rows.Select(x => x.ClientId).Distinct().ToList();

        var coachLinks = (await context.CoachClients
                .AsNoTracking()
                .Where(x => creatorIds.Contains(x.Coach.UserId) && clientIds.Contains(x.ClientId))
                .Select(x => new { x.Coach.UserId, x.ClientId })
                .ToListAsync(cancellationToken))
            .Select(x => (x.UserId, x.ClientId))
            .ToHashSet();

        var names = await CreatorNames(context, creatorIds, cancellationToken);

        var trainings = rows.Select(x => new TrainingAlerts.Training(
                x.Id, x.ClientId, x.ClientName, x.Name, x.SessionId, x.Date, x.StartedAt, x.EndedAt, x.IsCompleted,
                x.CreatedAt, names.GetValueOrDefault(x.CreatedBy) ?? "nepoznato",
                x.CreatedBy == x.ClientUserId || coachLinks.Contains((x.CreatedBy, x.ClientId))))
            .ToList();

        return TrainingAlerts.Find(trainings, day, timeZone);
    }

    public static TrainingAlertResponse ToResponse(TrainingAlerts.Alert alert)
    {
        var x = alert.Training;
        return new TrainingAlertResponse(x.Id, x.ClientId, x.ClientName, x.Name, x.SessionId, x.Date, x.StartedAt,
            x.EndedAt, x.IsCompleted, x.CreatedAt, x.CreatorName, alert.Reasons,
            alert.Reasons.Select(TrainingAlerts.Describe).ToList());
    }

    private record TrainingRow(Guid Id, Guid ClientId, Guid ClientUserId, string ClientName, string Name,
        Guid? SessionId, DateTimeOffset Date, DateTimeOffset? StartedAt, DateTimeOffset? EndedAt, bool IsCompleted,
        DateTimeOffset CreatedAt, Guid CreatedBy);

    private static readonly System.Linq.Expressions.Expression<Func<Database.Entities.Training, TrainingRow>> Row =
        x => new TrainingRow(x.Id, x.ClientId, x.Client.UserId, x.Client.FirstName + " " + x.Client.LastName, x.Name,
            x.SessionId, x.Date, x.StartedAt, x.EndedAt, x.IsCompleted, x.CreatedAt, x.CreatedBy);

    // Coach or administrator name, otherwise the username (e.g. "superadmin").
    private static async Task<Dictionary<Guid, string>> CreatorNames(ApexPerformanceContext context,
        List<Guid> userIds, CancellationToken cancellationToken)
    {
        var names = await context.Users
            .AsNoTracking()
            .Where(x => userIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.UserName, cancellationToken);

        foreach (var admin in await context.Administrators.AsNoTracking()
                     .Where(x => userIds.Contains(x.UserId))
                     .Select(x => new { x.UserId, Name = x.FirstName + " " + x.LastName })
                     .ToListAsync(cancellationToken))
            names[admin.UserId] = admin.Name;

        foreach (var coach in await context.Coaches.AsNoTracking()
                     .Where(x => userIds.Contains(x.UserId))
                     .Select(x => new { x.UserId, Name = x.FirstName + " " + x.LastName })
                     .ToListAsync(cancellationToken))
            names[coach.UserId] = coach.Name;

        return names;
    }
}

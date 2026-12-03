using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Features.Trainings;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.ExternalActivities;

/// <summary>
/// Workouts from other devices: a client sees their own, a coach those of their
/// clients and an administrator all (the same rules as trainings).
/// Optional query: clientId, from, to (on StartedAt).
/// </summary>
public class GetExternalActivitiesEndpoint : EndpointWithoutRequest<List<ExternalActivityResponse>>
{
    private const int Limit = 1000;

    private readonly ApexPerformanceContext _context;
    private readonly ICurrentUserService _currentUserService;

    public GetExternalActivitiesEndpoint(ApexPerformanceContext context, ICurrentUserService currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public override void Configure()
    {
        Get("api/external-activities");
        Options(x => x.WithTags("ExternalActivities"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var clientId = Query<Guid?>("clientId", isRequired: false);
        var from = Query<DateTimeOffset?>("from", isRequired: false);
        var to = Query<DateTimeOffset?>("to", isRequired: false);

        var activities = _context.ExternalActivities.AsNoTracking();

        if (TrainingAccess.IsAdministrator(_currentUserService))
        {
        }
        else if (_currentUserService.LoggedUserHasRole(UserRoles.Coach))
        {
            var clientIds = await _context.CoachClients
                .Where(x => x.Coach.UserId == _currentUserService.UserId)
                .Select(x => x.ClientId)
                .ToListAsync(cancellationToken);
            activities = activities.Where(x => clientIds.Contains(x.ClientId));
        }
        else if (_currentUserService.LoggedUserHasRole(UserRoles.Client))
        {
            activities = activities.Where(x => x.Client.UserId == _currentUserService.UserId);
        }
        else
        {
            await SendAsync([], cancellation: cancellationToken);
            return;
        }

        if (clientId is not null)
            activities = activities.Where(x => x.ClientId == clientId);
        if (from is not null)
            activities = activities.Where(x => x.StartedAt >= from);
        if (to is not null)
            activities = activities.Where(x => x.StartedAt < to);

        var list = await activities
            .OrderByDescending(x => x.StartedAt)
            .Take(Limit)
            .ToListAsync(cancellationToken);

        if (list.Count == 0)
        {
            await SendAsync([], cancellation: cancellationToken);
            return;
        }

        // A watch workout recorded during an Apex training is that training: the phone may
        // have sent it before the coach marked the training's end, so it is left out here too.
        var listClientIds = list.Select(x => x.ClientId).Distinct().ToList();
        var first = list.Min(x => x.StartedAt).AddDays(-1);
        var last = list.Max(x => x.EndedAt).AddDays(1);
        var trainings = (await _context.Trainings.AsNoTracking()
                .Where(x => listClientIds.Contains(x.ClientId) && x.StartedAt != null && x.EndedAt != null &&
                            x.StartedAt < last && x.EndedAt > first)
                .Select(x => new { x.ClientId, x.StartedAt, x.EndedAt })
                .ToListAsync(cancellationToken))
            .GroupBy(x => x.ClientId)
            .ToDictionary(g => g.Key, g => g.Select(t => (t.StartedAt!.Value, t.EndedAt!.Value)).ToList());

        var visible = list
            .Where(x => !trainings.TryGetValue(x.ClientId, out var own) ||
                        !ExternalActivityRules.OverlapsAnyTraining(x, own))
            .Select(ExternalActivityMapper.ToResponse)
            .ToList();

        await SendAsync(visible, cancellation: cancellationToken);
    }
}

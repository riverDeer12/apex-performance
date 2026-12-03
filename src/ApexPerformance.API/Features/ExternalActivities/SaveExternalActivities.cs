using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.ExternalActivities;

public record SaveExternalActivityItem(
    string Source,
    string? SourceApp,
    string ExternalId,
    string? ActivityType,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    int? DurationSeconds,
    double? DistanceMeters,
    double? ActiveEnergyKcal,
    int? AvgHeartRate,
    int? MaxHeartRate);

public record SaveExternalActivitiesRequest(List<SaveExternalActivityItem> Activities);

public record SaveExternalActivitiesResponse(int Created, int Updated);

/// <summary>
/// The client's phone sends workouts it read from Apple Health / Health Connect
/// (new ones since the last sync). Saved by ExternalId: sending one again updates it.
/// </summary>
public class SaveExternalActivitiesEndpoint : Endpoint<SaveExternalActivitiesRequest, SaveExternalActivitiesResponse>
{
    private readonly ApexPerformanceContext _context;
    private readonly ICurrentUserService _currentUserService;

    public SaveExternalActivitiesEndpoint(ApexPerformanceContext context, ICurrentUserService currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public override void Configure()
    {
        Put("api/external-activities");
        Roles(UserRoles.Client);
        Options(x => x.WithTags("ExternalActivities"));
    }

    public override async Task HandleAsync(SaveExternalActivitiesRequest request, CancellationToken cancellationToken)
    {
        var clientId = await _context.Clients
            .Where(x => x.UserId == _currentUserService.UserId)
            .Select(x => (Guid?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (clientId is null)
            ThrowError(ErrorCodes.NotFound);

        var items = ExternalActivityRules.Distinct(request.Activities);
        var externalIds = items.Select(x => x.ExternalId).ToList();

        var existing = await _context.ExternalActivities
            .Where(x => x.ClientId == clientId && externalIds.Contains(x.ExternalId))
            .ToListAsync(cancellationToken);

        int created = 0, updated = 0;

        foreach (var item in items)
        {
            var activity = existing.FirstOrDefault(x => x.Source == item.Source && x.ExternalId == item.ExternalId);

            if (activity is null)
            {
                activity = new ExternalActivity
                {
                    ClientId = clientId.Value,
                    Source = item.Source,
                    ExternalId = item.ExternalId,
                    ActivityType = ExternalActivityTypes.Other,
                    CreatedAt = DateTimeOffset.UtcNow
                };
                _context.ExternalActivities.Add(activity);
                created++;
            }
            else
            {
                updated++;
            }

            ExternalActivityRules.Apply(activity, item);
        }

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Two syncs of the same phone at once: the phone keeps its place and sends them again next time.
            ThrowError(ErrorCodes.AlreadyChanged);
        }

        await SendAsync(new SaveExternalActivitiesResponse(created, updated), cancellation: cancellationToken);
    }
}

public sealed class SaveExternalActivitiesValidator : Validator<SaveExternalActivitiesRequest>
{
    public SaveExternalActivitiesValidator()
    {
        RuleFor(x => x.Activities).NotNull().WithMessage(ErrorCodes.Required);
        RuleFor(x => x.Activities.Count).LessThanOrEqualTo(ExternalActivityRules.MaxBatch)
            .When(x => x.Activities is not null)
            .WithMessage(ErrorCodes.NotValid);
        RuleForEach(x => x.Activities).SetValidator(new SaveExternalActivityItemValidator());
    }
}

public sealed class SaveExternalActivityItemValidator : AbstractValidator<SaveExternalActivityItem>
{
    public SaveExternalActivityItemValidator()
    {
        RuleFor(x => x.Source).Must(x => ExternalActivitySources.All.Contains(x)).WithMessage(ErrorCodes.NotValid);
        RuleFor(x => x.ExternalId).NotEmpty().MaximumLength(200).WithMessage(ErrorCodes.NotValid);
        RuleFor(x => x.SourceApp).MaximumLength(100).WithMessage(ErrorCodes.NotValid);
        RuleFor(x => x.ActivityType).MaximumLength(64).WithMessage(ErrorCodes.NotValid);
        RuleFor(x => x).Must(x => x.EndedAt > x.StartedAt && x.EndedAt - x.StartedAt <= TimeSpan.FromDays(2))
            .WithMessage(ErrorCodes.NotValid);
        RuleFor(x => x.DurationSeconds).InclusiveBetween(0, 2 * 24 * 3600).WithMessage(ErrorCodes.NotValid);
        RuleFor(x => x.DistanceMeters).InclusiveBetween(0, 1_000_000).WithMessage(ErrorCodes.NotValid);
        RuleFor(x => x.ActiveEnergyKcal).InclusiveBetween(0, 20_000).WithMessage(ErrorCodes.NotValid);
        RuleFor(x => x.AvgHeartRate).InclusiveBetween(25, 250).WithMessage(ErrorCodes.NotValid);
        RuleFor(x => x.MaxHeartRate).InclusiveBetween(25, 250).WithMessage(ErrorCodes.NotValid);
    }
}

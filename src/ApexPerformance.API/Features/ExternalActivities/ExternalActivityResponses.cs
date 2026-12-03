using ApexPerformance.API.Database.Entities;

namespace ApexPerformance.API.Features.ExternalActivities;

public record ExternalActivityResponse(
    Guid Id,
    Guid ClientId,
    string Source,
    string? SourceApp,
    string ExternalId,
    string ActivityType,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    int DurationSeconds,
    double? DistanceMeters,
    double? ActiveEnergyKcal,
    int? AvgHeartRate,
    int? MaxHeartRate,
    DateTimeOffset CreatedAt);

public static class ExternalActivityMapper
{
    public static ExternalActivityResponse ToResponse(ExternalActivity x) => new(x.Id, x.ClientId, x.Source,
        x.SourceApp, x.ExternalId, x.ActivityType, x.StartedAt, x.EndedAt, x.DurationSeconds, x.DistanceMeters,
        x.ActiveEnergyKcal, x.AvgHeartRate, x.MaxHeartRate, x.CreatedAt);
}

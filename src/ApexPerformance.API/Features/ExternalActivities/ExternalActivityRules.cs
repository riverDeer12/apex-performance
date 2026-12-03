using ApexPerformance.API.Constants;
using ApexPerformance.API.Database.Entities;

namespace ApexPerformance.API.Features.ExternalActivities;

/// <summary>
/// Rules shared by saving and reading external activities, kept apart from
/// the endpoints so they are tested without a database.
/// </summary>
public static class ExternalActivityRules
{
    public const int MaxBatch = 200;

    /// <summary>
    /// A workout that covers more than half of an Apex training's marked time is
    /// that training itself (the watch recorded it), not another activity.
    /// </summary>
    public static bool OverlapsTraining(DateTimeOffset startedAt, DateTimeOffset endedAt,
        DateTimeOffset trainingStart, DateTimeOffset trainingEnd)
    {
        var shorter = Math.Min((endedAt - startedAt).TotalSeconds, (trainingEnd - trainingStart).TotalSeconds);
        if (shorter <= 0)
            return false;

        var overlap = (Min(endedAt, trainingEnd) - Max(startedAt, trainingStart)).TotalSeconds;
        return overlap > shorter / 2;
    }

    public static bool OverlapsAnyTraining(ExternalActivity activity,
        IEnumerable<(DateTimeOffset Start, DateTimeOffset End)> trainings)
        => trainings.Any(t => OverlapsTraining(activity.StartedAt, activity.EndedAt, t.Start, t.End));

    /// <summary>
    /// The last of each ExternalId in the batch wins; the phone may send one twice.
    /// </summary>
    public static List<SaveExternalActivityItem> Distinct(IEnumerable<SaveExternalActivityItem> items)
        => items.GroupBy(x => (x.Source, x.ExternalId))
            .Select(g => g.Last())
            .ToList();

    /// <summary>
    /// Copies the sent values onto a new or existing row.
    /// </summary>
    public static void Apply(ExternalActivity target, SaveExternalActivityItem item)
    {
        target.SourceApp = string.IsNullOrWhiteSpace(item.SourceApp) ? null : item.SourceApp.Trim();
        target.ActivityType = ExternalActivityTypes.Normalize(item.ActivityType);
        target.StartedAt = item.StartedAt;
        target.EndedAt = item.EndedAt;
        target.DurationSeconds = item.DurationSeconds is > 0
            ? item.DurationSeconds.Value
            : (int)Math.Round((item.EndedAt - item.StartedAt).TotalSeconds);
        target.DistanceMeters = item.DistanceMeters is > 0 ? Math.Round(item.DistanceMeters.Value, 1) : null;
        target.ActiveEnergyKcal = item.ActiveEnergyKcal is > 0 ? Math.Round(item.ActiveEnergyKcal.Value, 1) : null;
        target.AvgHeartRate = item.AvgHeartRate is > 0 ? item.AvgHeartRate : null;
        target.MaxHeartRate = item.MaxHeartRate is > 0 ? item.MaxHeartRate : null;
    }

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;
    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
}

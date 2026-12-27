using ApexPerformance.API.Database;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Trainings;

/// <summary>
/// Who started, ended and completed trainings saved before the signature existed (23.12.2026),
/// from the temporal history of Trainings: the user who saved the version in which the value got
/// its current value. Times and completion are changed only by requests of logged in users
/// (ChangeTrainingTimes, ChangeTrainingCompletion, UpdateTraining), never by background jobs,
/// so UpdatedBy of that version is the one who did it. What can't be found stays null.
/// </summary>
public static class TrainingSignatureBackfill
{
    public sealed record HistoryVersion(
        DateTime PeriodStart,
        DateTimeOffset? StartedAt,
        DateTimeOffset? EndedAt,
        bool IsCompleted,
        Guid CreatedBy,
        Guid UpdatedBy);

    public sealed record Result(Guid? StartedBy, Guid? EndedBy, Guid? CompletedBy);

    public static Result Resolve(IEnumerable<HistoryVersion> versions)
    {
        var ordered = versions.OrderBy(x => x.PeriodStart).ToList();
        if (ordered.Count == 0) return new Result(null, null, null);

        var current = ordered[^1];

        return new Result(
            current.StartedAt is null ? null : SetBy(ordered, x => x.StartedAt == current.StartedAt),
            current.EndedAt is null ? null : SetBy(ordered, x => x.EndedAt == current.EndedAt),
            current.IsCompleted ? SetBy(ordered, x => x.IsCompleted) : null);
    }

    // The user who saved the first version of the last run of versions with the current value.
    private static Guid? SetBy(List<HistoryVersion> ordered, Func<HistoryVersion, bool> hasCurrentValue)
    {
        var index = ordered.Count - 1;
        while (index > 0 && hasCurrentValue(ordered[index - 1]))
            index--;

        var version = ordered[index];
        var user = version.UpdatedBy != Guid.Empty ? version.UpdatedBy : version.CreatedBy;
        return user == Guid.Empty ? null : user;
    }
}

/// <summary>
/// Fills the missing signature of older trainings at start-up. Only empty fields are set, with
/// ExecuteUpdate, so UpdatedBy and the change history stay as they were; running it again
/// changes nothing.
/// </summary>
public class TrainingSignatureBackfillJob
{
    private const int ChunkSize = 200;

    private readonly ApexPerformanceContext _context;

    public TrainingSignatureBackfillJob(ApexPerformanceContext context)
    {
        _context = context;
    }

    public async Task<int> FillMissingAsync()
    {
        var missing = await _context.Trainings
            .IgnoreQueryFilters()
            .Where(x => (x.StartedAt != null && x.StartedBy == null) ||
                        (x.EndedAt != null && x.EndedBy == null) ||
                        (x.IsCompleted && x.CompletedBy == null))
            .Select(x => new { x.Id, x.StartedBy, x.EndedBy, x.CompletedBy })
            .ToListAsync();

        var filled = 0;

        foreach (var chunk in missing.Chunk(ChunkSize))
        {
            var ids = chunk.Select(x => x.Id).ToList();

            var versions = await _context.Trainings
                .TemporalAll()
                .IgnoreQueryFilters()
                .Where(x => ids.Contains(x.Id))
                .Select(x => new
                {
                    x.Id,
                    PeriodStart = EF.Property<DateTime>(x, "PeriodStart"),
                    x.StartedAt,
                    x.EndedAt,
                    x.IsCompleted,
                    x.CreatedBy,
                    x.UpdatedBy
                })
                .ToListAsync();

            foreach (var training in chunk)
            {
                var result = TrainingSignatureBackfill.Resolve(versions
                    .Where(x => x.Id == training.Id)
                    .Select(x => new TrainingSignatureBackfill.HistoryVersion(
                        x.PeriodStart, x.StartedAt, x.EndedAt, x.IsCompleted, x.CreatedBy, x.UpdatedBy)));

                // Only when something is found for an empty field: each update is a new history version.
                var fillsSomething = (training.StartedBy is null && result.StartedBy is not null) ||
                                     (training.EndedBy is null && result.EndedBy is not null) ||
                                     (training.CompletedBy is null && result.CompletedBy is not null);
                if (!fillsSomething) continue;

                await _context.Trainings
                    .IgnoreQueryFilters()
                    .Where(x => x.Id == training.Id)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(x => x.StartedBy, x => x.StartedBy ?? result.StartedBy)
                        .SetProperty(x => x.EndedBy, x => x.EndedBy ?? result.EndedBy)
                        .SetProperty(x => x.CompletedBy, x => x.CompletedBy ?? result.CompletedBy));
                filled++;
            }
        }

        return filled;
    }
}

using ApexPerformance.API.Constants;
using ApexPerformance.API.Features.Profile;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Shared.DataTransferObjects;

namespace ApexPerformance.API.Features.Trainings;

public record TrainingExerciseSetResponse(
    Guid Id,
    int Order,
    string? Reps,
    decimal? Weight,
    // Done right after the previous set (drop set).
    bool IsDropSet,
    // How long the set lasted, in seconds (e.g. plank).
    int? DurationSeconds,
    // Distance covered, in metres, for workouts with a pace type.
    int? DistanceMeters
);

public record TrainingExerciseResponse(
    Guid Id,
    Guid WorkoutId,
    // Persisted JSON with workout name translations.
    string WorkoutName,
    int Order,
    string? Note,
    List<TrainingExerciseSetResponse> Sets,
    bool IsSupersetWithPrevious,
    // WorkoutPaceTypes of the workout, sets with a distance show this pace.
    string? PaceType = null
);

public record TrainingResponse(
    Guid Id,
    string Name,
    DateTimeOffset Date,
    string? Note,
    bool IsCompleted,
    DateTimeOffset? CompletedAt,
    PersonDataDto Client,
    List<TrainingExerciseResponse> Exercises,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    // When the training really started and ended (null until marked).
    DateTimeOffset? StartedAt = null,
    DateTimeOffset? EndedAt = null,
    // Client's heart rate in between, beats per minute (null until the client's phone sends it).
    TrainingHeartRateResponse? HeartRate = null,
    // Shared by the trainings of clients training at the same time (null on its own).
    Guid? SessionId = null,
    // Who created, started, ended and completed it (since 23.12.2026; null in answers that don't load it).
    TrainingSignatureResponse? Signature = null,
    // What saving it did to the client's credits (since 29.12.2026; only in the answer of POST api/trainings).
    TrainingCreditResponse? Credit = null
);

// Source: where the client's phone read it (HeartRateSources), shown to the coach.
public record TrainingHeartRateResponse(int Min, int Max, int Average, string? Source = null);

public record TrainingExerciseSetRequest(
    string? Reps,
    decimal? Weight,
    // Optional, set is done right after the previous one (drop set).
    bool IsDropSet = false,
    // Optional, how long the set lasted in seconds (e.g. plank).
    int? DurationSeconds = null,
    // Optional, distance covered in metres (e.g. rowing 2000 m).
    int? DistanceMeters = null
);

public record TrainingExerciseRequest(
    Guid Workout,
    string? Note,
    List<TrainingExerciseSetRequest>? Sets,
    // Optional, exercise is done right after the previous one (superset).
    bool IsSupersetWithPrevious = false
);

public static class TrainingMapper
{
    public static TrainingResponse ToResponse(Training training) => ToResponse(training, UserPictures.None);

    public static TrainingResponse ToResponse(Training training, UserPictures pictures)
        => ToResponse(training, pictures, null);

    public static TrainingResponse ToResponse(Training training, UserPictures pictures, TrainingPeople? people) => new(
        training.Id,
        training.Name,
        training.Date,
        training.Note,
        training.IsCompleted,
        training.CompletedAt,
        new PersonDataDto(training.Client.Id, training.Client.FirstName, training.Client.LastName,
            training.Client.FullName, PictureUrl: pictures.UrlFor(training.Client.UserId)),
        training.Exercises
            .OrderBy(x => x.Order)
            .Select(x => new TrainingExerciseResponse(x.Id, x.WorkoutId, x.Workout.Name, x.Order, x.Note,
                x.Sets
                    .OrderBy(set => set.Order)
                    .Select(set => new TrainingExerciseSetResponse(set.Id, set.Order, set.Reps, set.Weight,
                        set.IsDropSet, set.DurationSeconds, set.DistanceMeters))
                    .ToList(),
                x.IsSupersetWithPrevious, x.Workout.PaceType))
            .ToList(),
        training.CreatedAt,
        training.UpdatedAt,
        training.StartedAt,
        training.EndedAt,
        HeartRateOf(training),
        training.SessionId,
        people?.SignatureOf(training));

    public static TrainingHeartRateResponse? HeartRateOf(Training training)
        => training is { HeartRateMin: { } min, HeartRateMax: { } max, HeartRateAverage: { } average }
            ? new TrainingHeartRateResponse(min, max, average,
                // Saved before the source was kept: only iPhones sent heart rate then.
                training.HeartRateSource ?? HeartRateSources.AppleHealth)
            : null;

    /// <summary>
    /// Exercises and their sets in the order they are given.
    /// </summary>
    public static List<TrainingExercise> ToExercises(IEnumerable<TrainingExerciseRequest>? exercises)
        => (exercises ?? []).Select((x, index) => new TrainingExercise
        {
            WorkoutId = x.Workout,
            Order = index,
            Note = string.IsNullOrWhiteSpace(x.Note) ? null : x.Note.Trim(),
            // First exercise has no previous one to be in a superset with.
            IsSupersetWithPrevious = index > 0 && x.IsSupersetWithPrevious,
            Sets = (x.Sets ?? []).Select((set, setIndex) => new TrainingExerciseSet
            {
                Order = setIndex,
                Reps = string.IsNullOrWhiteSpace(set.Reps) ? null : set.Reps.Trim(),
                Weight = set.Weight,
                // First set has no previous one to drop from.
                IsDropSet = setIndex > 0 && set.IsDropSet,
                DurationSeconds = set.DurationSeconds,
                DistanceMeters = set.DistanceMeters
            }).ToList()
        }).ToList();
}

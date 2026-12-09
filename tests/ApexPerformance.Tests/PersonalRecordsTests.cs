using ApexPerformance.API.Constants;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Services.Implementation;

namespace ApexPerformance.Tests;

public class PersonalRecordsTests
{
    private static readonly Guid ClientId = Guid.NewGuid();
    private static readonly Guid Squat = Guid.NewGuid();
    private static readonly Guid Plank = Guid.NewGuid();
    private static readonly Guid Rowing = Guid.NewGuid();

    private static TrainingExerciseSet Set(string? reps = null, decimal? weight = null, int? seconds = null,
        int? meters = null)
        => new() { Reps = reps, Weight = weight, DurationSeconds = seconds, DistanceMeters = meters };

    private static Training Training(DateTimeOffset date, params (Guid Workout, TrainingExerciseSet[] Sets)[] exercises)
        => new()
        {
            Id = Guid.NewGuid(),
            Name = "Trening",
            Client = null!,
            ClientId = ClientId,
            Date = date,
            IsCompleted = true,
            Exercises = exercises
                .Select(x => new TrainingExercise { WorkoutId = x.Workout, Sets = x.Sets.ToList() })
                .ToList()
        };

    private static readonly DateTimeOffset Day1 = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Day2 = Day1.AddDays(7);

    // ParseReps ---------------------------------------------------------------------

    [Theory]
    [InlineData("10", 10)]
    [InlineData(" 8 ", 8)]
    [InlineData("8-12", 10)]
    [InlineData("8 - 11", 9.5)]
    [InlineData("2,5", 2.5)]
    [InlineData("1.5-2.5", 2)]
    public void Reps_are_a_number_or_the_middle_of_a_range(string value, double expected)
    {
        Assert.Equal((decimal)expected, PersonalRecordService.ParseReps(value));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("30 s")]
    [InlineData("max")]
    [InlineData("10x")]
    public void Text_that_is_not_repetitions_is_null(string? value)
    {
        Assert.Null(PersonalRecordService.ParseReps(value));
    }

    // CalculateRecords --------------------------------------------------------------

    [Fact]
    public void Heaviest_set_and_estimated_one_rep_max_are_records()
    {
        var records = PersonalRecordService.CalculateRecords(ClientId,
            [Training(Day1, (Squat, [Set("10", 60), Set("3", 80)]))]);

        var maxWeight = Assert.Single(records, x => x.Type == PersonalRecordTypes.MaxWeight);
        Assert.Equal(80, maxWeight.Value);
        Assert.Equal(3, maxWeight.Reps);

        // Epley: 60 * (1 + 10/30) = 80, 80 * (1 + 3/30) = 88.
        var oneRepMax = Assert.Single(records, x => x.Type == PersonalRecordTypes.EstimatedOneRepMax);
        Assert.Equal(88, oneRepMax.Value);
        Assert.Equal(80, oneRepMax.Weight);
        Assert.All(records, x => Assert.Equal(Day1, x.AchievedAt));
        Assert.All(records, x => Assert.Equal(ClientId, x.ClientId));
    }

    [Fact]
    public void A_new_record_is_added_only_when_the_previous_best_is_beaten()
    {
        var records = PersonalRecordService.CalculateRecords(ClientId,
        [
            Training(Day1, (Squat, [Set("5", 100)])),
            Training(Day2, (Squat, [Set("5", 100)])),
            Training(Day2.AddDays(7), (Squat, [Set("5", 105)]))
        ]);

        var maxWeights = records.Where(x => x.Type == PersonalRecordTypes.MaxWeight).ToList();
        Assert.Equal([100m, 105m], maxWeights.Select(x => x.Value));
        Assert.Equal(Day2.AddDays(7), maxWeights[^1].AchievedAt);
    }

    [Fact]
    public void Held_sets_count_by_duration_not_weight()
    {
        var records = PersonalRecordService.CalculateRecords(ClientId,
            [Training(Day1, (Plank, [Set(seconds: 45), Set(weight: 10, seconds: 60)]))]);

        var longest = Assert.Single(records);
        Assert.Equal(PersonalRecordTypes.LongestDuration, longest.Type);
        Assert.Equal(60, longest.Value);
        Assert.Equal(10, longest.Weight);
    }

    [Fact]
    public void A_lift_with_a_duration_is_still_a_lift()
    {
        var records = PersonalRecordService.CalculateRecords(ClientId,
            [Training(Day1, (Squat, [Set("8", 70, seconds: 40)]))]);

        Assert.Contains(records, x => x.Type == PersonalRecordTypes.MaxWeight && x.Value == 70);
        Assert.DoesNotContain(records, x => x.Type == PersonalRecordTypes.LongestDuration);
    }

    [Fact]
    public void Sets_with_text_that_is_not_repetitions_are_not_lifting_records()
    {
        var records = PersonalRecordService.CalculateRecords(ClientId,
            [Training(Day1, (Squat, [Set("30 s", 200), Set("5", 50)]))]);

        Assert.Equal(50, Assert.Single(records, x => x.Type == PersonalRecordTypes.MaxWeight).Value);
    }

    [Fact]
    public void Distance_sets_have_longest_distance_and_fastest_pace()
    {
        var records = PersonalRecordService.CalculateRecords(ClientId,
            [Training(Day1, (Rowing, [Set(meters: 2000, seconds: 480), Set(meters: 500, seconds: 100)]))]);

        Assert.Equal(2000, Assert.Single(records, x => x.Type == PersonalRecordTypes.LongestDistance).Value);
        // 500 m in 100 s = 300 m/min, faster than 2000 m in 480 s = 250 m/min.
        Assert.Equal(300, Assert.Single(records, x => x.Type == PersonalRecordTypes.FastestPace).Value);
        Assert.DoesNotContain(records, x => x.Type == PersonalRecordTypes.LongestDuration);
    }

    [Fact]
    public void Distance_without_duration_has_no_pace()
    {
        var records = PersonalRecordService.CalculateRecords(ClientId,
            [Training(Day1, (Rowing, [Set(meters: 1000)]))]);

        Assert.Equal(PersonalRecordTypes.LongestDistance, Assert.Single(records).Type);
    }

    [Fact]
    public void Each_workout_has_its_own_records()
    {
        var records = PersonalRecordService.CalculateRecords(ClientId,
            [Training(Day1, (Squat, [Set("5", 100)]), (Plank, [Set(seconds: 30)]))]);

        Assert.Equal(2, records.Count(x => x.WorkoutId == Squat));
        Assert.Single(records, x => x.WorkoutId == Plank);
    }

    [Fact]
    public void Sets_without_weight_or_duration_give_no_records()
    {
        Assert.Empty(PersonalRecordService.CalculateRecords(ClientId,
            [Training(Day1, (Squat, [Set("10"), Set("10", 0)]))]));
    }
}

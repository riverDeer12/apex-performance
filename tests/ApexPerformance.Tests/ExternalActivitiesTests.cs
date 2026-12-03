using System.Text.Json;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Features.ExternalActivities;
using ApexPerformance.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.Tests;

public class ExternalActivitiesTests
{
    private static readonly DateTimeOffset Nine = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static SaveExternalActivityItem Item(string externalId = "A", string? type = "running",
        int? duration = null, string source = ExternalActivitySources.AppleHealth, int minutes = 45) => new(
        source, "Garmin Connect", externalId, type, Nine, Nine.AddMinutes(minutes), duration, 8012.345, 512.26,
        142, 171);

    private static readonly SaveExternalActivitiesValidator Validator = new();

    [Theory]
    [InlineData("running", "running")]
    [InlineData(" Cycling ", "cycling")]
    [InlineData("kitesurfing", "other")]
    [InlineData(null, "other")]
    public void Unknown_types_are_other(string? sent, string stored)
        => Assert.Equal(stored, ExternalActivityTypes.Normalize(sent));

    [Fact]
    public void Apply_copies_and_rounds_values()
    {
        var activity = new ExternalActivity { Source = "", ExternalId = "", ActivityType = "" };
        ExternalActivityRules.Apply(activity, Item(type: "HIIT"));

        Assert.Equal("hiit", activity.ActivityType);
        Assert.Equal(45 * 60, activity.DurationSeconds);
        Assert.Equal(8012.3, activity.DistanceMeters);
        Assert.Equal(512.3, activity.ActiveEnergyKcal);
        Assert.Equal("Garmin Connect", activity.SourceApp);
        Assert.Equal(142, activity.AvgHeartRate);
    }

    [Fact]
    public void Sent_duration_wins_over_start_and_end()
    {
        // Paused workouts: the moving time is shorter than end minus start.
        var activity = new ExternalActivity { Source = "", ExternalId = "", ActivityType = "" };
        ExternalActivityRules.Apply(activity, Item(duration: 1800));
        Assert.Equal(1800, activity.DurationSeconds);
    }

    [Fact]
    public void Duplicates_in_a_batch_are_saved_once()
    {
        var items = ExternalActivityRules.Distinct([Item("A"), Item("B"), Item("A", "cycling"),
            Item("A", source: ExternalActivitySources.HealthConnect)]);

        Assert.Equal(3, items.Count);
        Assert.Equal("cycling", items.Single(x => x is { ExternalId: "A", Source: ExternalActivitySources.AppleHealth }).ActivityType);
    }

    [Fact]
    public void Validation()
    {
        Assert.True(Validator.Validate(new SaveExternalActivitiesRequest([Item()])).IsValid);
        Assert.True(Validator.Validate(new SaveExternalActivitiesRequest([])).IsValid);
        Assert.False(Validator.Validate(new SaveExternalActivitiesRequest([Item(source: "garmin")])).IsValid);
        Assert.False(Validator.Validate(new SaveExternalActivitiesRequest([Item("")])).IsValid);
        Assert.False(Validator.Validate(new SaveExternalActivitiesRequest([Item(minutes: 0)])).IsValid);
        Assert.False(Validator.Validate(new SaveExternalActivitiesRequest([Item() with { AvgHeartRate = 300 }])).IsValid);
        Assert.False(Validator.Validate(new SaveExternalActivitiesRequest(
            Enumerable.Range(0, ExternalActivityRules.MaxBatch + 1).Select(i => Item(i.ToString())).ToList())).IsValid);
    }

    [Theory]
    // The whole training recorded on the watch.
    [InlineData(0, 60, true)]
    // Watch started 10 min late and stopped 10 min early.
    [InlineData(10, 50, true)]
    // A run before the training that ended as it started.
    [InlineData(-45, 0, false)]
    // A walk that covers the first 20 minutes of a one-hour training.
    [InlineData(-30, 20, false)]
    // Half exactly is not more than half.
    [InlineData(30, 90, false)]
    public void Overlap_with_training_over_half(int startMinutes, int endMinutes, bool overlaps)
        => Assert.Equal(overlaps, ExternalActivityRules.OverlapsTraining(Nine.AddMinutes(startMinutes),
            Nine.AddMinutes(endMinutes), Nine, Nine.AddMinutes(60)));

    [Fact]
    public void Response_json_names()
    {
        var activity = new ExternalActivity
        {
            Source = ExternalActivitySources.HealthConnect, ExternalId = "x1", ActivityType = "cycling",
            StartedAt = Nine, EndedAt = Nine.AddHours(1), DurationSeconds = 3600
        };
        var json = JsonSerializer.Serialize(ExternalActivityMapper.ToResponse(activity),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var document = JsonDocument.Parse(json);

        Assert.Equal("health_connect", document.RootElement.GetProperty("source").GetString());
        Assert.Equal(3600, document.RootElement.GetProperty("durationSeconds").GetInt32());
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("distanceMeters").ValueKind);
        Assert.Equal("cycling", document.RootElement.GetProperty("activityType").GetString());
    }

    [Fact]
    public void Model_has_one_row_per_client_source_and_external_id()
    {
        using var context = new ApexPerformanceContext(new DbContextOptionsBuilder<ApexPerformanceContext>()
            .UseSqlServer("Server=unused;Database=unused").Options, new NoUser());
        var entity = context.Model.FindEntityType(typeof(ExternalActivity))!;

        Assert.Equal("ExternalActivities", entity.GetTableName());
        var index = Assert.Single(entity.GetIndexes(), x => x.IsUnique);
        Assert.Equal(["ClientId", "Source", "ExternalId"], index.Properties.Select(x => x.Name));
        Assert.NotNull(entity.GetQueryFilter());
    }

    private sealed class NoUser : ICurrentUserService
    {
        public Guid UserId => Guid.Empty;
        public bool LoggedUserHasRole(string requiredRole) => false;
    }
}

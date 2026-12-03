using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ApexPerformance.API.Database.Entities;

/// <summary>
/// Workout the client did outside Apex (Garmin Connect, Apple Watch, Strava,
/// Polar, Samsung Health, Google Fit...), read by the client's phone from Apple
/// Health (iPhone) or Health Connect (Android) and sent here so the client and
/// their coach see it next to the Apex trainings. Only the summary is kept.
/// </summary>
public class ExternalActivity
{
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    [Key]
    public Guid Id { get; set; }

    public Guid ClientId { get; set; }
    public Client Client { get; set; } = null!;

    // An ExternalActivitySources value: where the phone read it.
    public required string Source { get; set; }

    // App that wrote the workout into Apple Health / Health Connect, e.g. "Garmin Connect".
    public string? SourceApp { get; set; }

    // HKWorkout UUID or Health Connect record id, unique per client and source.
    public required string ExternalId { get; set; }

    // An ExternalActivityTypes value.
    public required string ActivityType { get; set; }

    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset EndedAt { get; set; }
    public int DurationSeconds { get; set; }

    public double? DistanceMeters { get; set; }
    public double? ActiveEnergyKcal { get; set; }
    public int? AvgHeartRate { get; set; }
    public int? MaxHeartRate { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

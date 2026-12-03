namespace ApexPerformance.API.Constants;

/// <summary>
/// Kinds of workouts read from Apple Health / Health Connect. The apps map
/// HKWorkoutActivityType and Health Connect exercise types to these; anything
/// else is "other".
/// </summary>
public static class ExternalActivityTypes
{
    public const string Running = "running";
    public const string Walking = "walking";
    public const string Hiking = "hiking";
    public const string Cycling = "cycling";
    public const string Swimming = "swimming";
    public const string Rowing = "rowing";
    public const string Elliptical = "elliptical";
    public const string StairClimbing = "stair_climbing";
    public const string Strength = "strength";
    public const string Functional = "functional";
    public const string Hiit = "hiit";
    public const string Yoga = "yoga";
    public const string Pilates = "pilates";
    public const string Mobility = "mobility";
    public const string Dance = "dance";
    public const string MartialArts = "martial_arts";
    public const string Racket = "racket";
    public const string TeamSport = "team_sport";
    public const string WinterSport = "winter_sport";
    public const string Other = "other";

    public static readonly IReadOnlyList<string> All =
    [
        Running, Walking, Hiking, Cycling, Swimming, Rowing, Elliptical, StairClimbing, Strength, Functional,
        Hiit, Yoga, Pilates, Mobility, Dance, MartialArts, Racket, TeamSport, WinterSport, Other
    ];

    /// <summary>
    /// Types a newer app knows and this server does not are kept as "other".
    /// </summary>
    public static string Normalize(string? type)
    {
        var value = type?.Trim().ToLowerInvariant();
        return value is not null && All.Contains(value) ? value : Other;
    }
}

/// <summary>
/// Where the phone read an external activity.
/// </summary>
public static class ExternalActivitySources
{
    public const string AppleHealth = HeartRateSources.AppleHealth;
    public const string HealthConnect = HeartRateSources.HealthConnect;

    public static readonly IReadOnlyList<string> All = [AppleHealth, HealthConnect];
}

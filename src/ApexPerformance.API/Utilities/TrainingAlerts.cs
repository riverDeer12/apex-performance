namespace ApexPerformance.API.Utilities;

/// <summary>
/// Trainings of a day that may have been saved by mistake, for the daily alert to the owner
/// and its preview for administrators: nothing is changed or blocked, a person decides. Since
/// 21.12.2026, when a session of two clients was saved from the superadmin account, one client
/// started and the other marked completed, and the coach only learned of it from the client
/// list. No database here, so it is unit tested.
/// </summary>
public static class TrainingAlerts
{
    public const string TwoTrainingsOneDay = "two-trainings-one-day";
    public const string CompletedInSessionWithoutTimes = "completed-in-session-without-times";
    public const string NotSavedByCoach = "not-saved-by-coach";
    public const string AddedLateToSession = "added-late-to-session";

    // A client added to a session this long after its start, with the session's start.
    public static readonly TimeSpan LateAfter = TimeSpan.FromMinutes(10);

    public record Training(
        Guid Id,
        Guid ClientId,
        string ClientName,
        string Name,
        Guid? SessionId,
        DateTimeOffset Date,
        DateTimeOffset? StartedAt,
        DateTimeOffset? EndedAt,
        bool IsCompleted,
        DateTimeOffset CreatedAt,
        string CreatorName,
        // The creator is a coach of the client, or the client (own trainings, imports).
        bool CreatorIsCoachOrClient);

    public record Alert(Training Training, List<string> Reasons);

    /// <summary>The day of a training: when it started, otherwise its date.</summary>
    public static DateOnly DayOf(Training training, TimeZoneInfo timeZone)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(training.StartedAt ?? training.Date, timeZone).DateTime);

    /// <summary>
    /// The trainings of <paramref name="day"/> or created on it that look like a mistake,
    /// with why. <paramref name="trainings"/> must hold, besides them, every training of
    /// their clients on that day and the other trainings of their sessions.
    /// </summary>
    public static List<Alert> Find(IReadOnlyCollection<Training> trainings, DateOnly day, TimeZoneInfo timeZone)
    {
        DateOnly CreatedDay(Training x) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(x.CreatedAt, timeZone).DateTime);

        var ofDay = trainings.Where(x => DayOf(x, timeZone) == day).ToList();
        var checkedOnes = trainings.Where(x => DayOf(x, timeZone) == day || CreatedDay(x) == day).ToList();

        var clientsWithTwo = ofDay.GroupBy(x => x.ClientId).Where(x => x.Count() > 1).Select(x => x.Key).ToHashSet();

        var alerts = new List<Alert>();

        foreach (var training in checkedOnes)
        {
            var reasons = new List<string>();

            if (clientsWithTwo.Contains(training.ClientId) && DayOf(training, timeZone) == day)
                reasons.Add(TwoTrainingsOneDay);

            // In a session the time is shared: a completed one without it wasn't trained there.
            if (training.SessionId is not null && training.IsCompleted && training.StartedAt is null)
                reasons.Add(CompletedInSessionWithoutTimes);

            if (!training.CreatorIsCoachOrClient)
                reasons.Add(NotSavedByCoach);

            if (IsAddedLate(training, trainings))
                reasons.Add(AddedLateToSession);

            if (reasons.Count > 0)
                alerts.Add(new Alert(training, reasons));
        }

        return alerts.OrderBy(x => x.Training.ClientName).ThenBy(x => x.Training.CreatedAt).ToList();
    }

    /// <summary>
    /// A client added to a saved session well after it started, with its start: the session's
    /// other trainings were saved earlier by another client, and this one starts with them.
    /// </summary>
    public static bool IsAddedLate(Training training, IEnumerable<Training> trainings)
    {
        if (training.SessionId is not { } sessionId || training.StartedAt is not { } startedAt)
            return false;

        if (training.CreatedAt <= startedAt + LateAfter)
            return false;

        return trainings.Any(other =>
            other.Id != training.Id && other.SessionId == sessionId && other.ClientId != training.ClientId &&
            other.CreatedAt < training.CreatedAt.AddMinutes(-1) &&
            other.StartedAt is { } otherStart && Math.Abs((otherStart - startedAt).TotalSeconds) <= 1);
    }

    /// <summary>Why a training is listed, in Croatian, for the email and the admin page.</summary>
    public static string Describe(string reason) => reason switch
    {
        TwoTrainingsOneDay => "klijent ima više treninga isti dan",
        CompletedInSessionWithoutTimes => "u sesiji, a označen završenim bez početka i kraja",
        NotSavedByCoach => "nije ga spremio klijentov trener",
        AddedLateToSession => "dodan u sesiju dugo nakon početka, s njezinim starim vremenom",
        _ => reason
    };
}

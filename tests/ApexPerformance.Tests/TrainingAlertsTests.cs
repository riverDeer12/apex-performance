using ApexPerformance.API.BackgroundJobs;
using ApexPerformance.API.Utilities;

namespace ApexPerformance.Tests;

public class TrainingAlertsTests
{
    private static readonly TimeZoneInfo Croatia =
        TimeZoneInfo.TryFindSystemTimeZoneById("Europe/Zagreb", out var zone) ? zone : TimeZoneInfo.Utc;

    private static readonly DateOnly Day = new(2026, 12, 21);
    private static readonly TimeSpan Cet = TimeSpan.FromHours(1);
    private static readonly Guid Ana = Guid.NewGuid();
    private static readonly Guid Ivo = Guid.NewGuid();
    private static readonly Guid Luka = Guid.NewGuid();
    private static readonly Guid Petra = Guid.NewGuid();

    private static DateTimeOffset At(int hour, int minute, int second = 0) => new(2026, 12, 21, hour, minute, second, Cet);

    private static TrainingAlerts.Training Training(Guid client, DateTimeOffset created, DateTimeOffset? started = null,
        DateTimeOffset? ended = null, bool completed = false, Guid? session = null, bool byCoach = true,
        DateTimeOffset? date = null)
        => new(Guid.NewGuid(), client, client == Ana ? "Ana" : client == Ivo ? "Ivo" : "Klijent", "Lower Body",
            session, date ?? started ?? created, started, ended, completed, created, byCoach ? "Trener" : "superadmin",
            byCoach);

    private static List<string> ReasonsOf(List<TrainingAlerts.Alert> alerts, TrainingAlerts.Training training)
        => alerts.SingleOrDefault(x => x.Training.Id == training.Id)?.Reasons ?? [];

    [Fact]
    public void The_trainings_of_21_december_are_listed()
    {
        // As in the database: a planned one for Ana, then a session of Ana and Ivo saved
        // from the superadmin account, Ana started, Ivo marked completed; Ana ended at 17:40.
        var session = Guid.NewGuid();
        var planned = Training(Ana, At(15, 54, 6), byCoach: false);
        var ana = Training(Ana, At(15, 58, 53), At(15, 58, 12), At(17, 40, 22), completed: true, session: session,
            byCoach: false);
        var ivo = Training(Ivo, At(15, 58, 54), completed: true, session: session, byCoach: false,
            date: At(15, 58, 36));

        var alerts = TrainingAlerts.Find([planned, ana, ivo], Day, Croatia);

        Assert.Equal([TrainingAlerts.TwoTrainingsOneDay, TrainingAlerts.NotSavedByCoach], ReasonsOf(alerts, planned));
        Assert.Equal([TrainingAlerts.TwoTrainingsOneDay, TrainingAlerts.NotSavedByCoach], ReasonsOf(alerts, ana));
        Assert.Equal([TrainingAlerts.CompletedInSessionWithoutTimes, TrainingAlerts.NotSavedByCoach],
            ReasonsOf(alerts, ivo));
    }

    [Fact]
    public void A_normal_session_saved_by_the_coach_is_not_listed()
    {
        var session = Guid.NewGuid();
        var luka = Training(Luka, At(17, 0, 30), At(16, 0), At(17, 0), completed: true, session: session);
        var petra = Training(Petra, At(17, 0, 31), At(16, 0), At(17, 0), completed: true, session: session);
        // A completed training on its own without times (written in afterwards) is fine too.
        var logged = Training(Ivo, At(19, 0), completed: true);

        Assert.Empty(TrainingAlerts.Find([luka, petra, logged], Day, Croatia));
    }

    [Fact]
    public void A_client_added_late_to_a_saved_session_is_listed()
    {
        var session = Guid.NewGuid();
        var luka = Training(Luka, At(16, 5), At(16, 0), session: session);
        var petra = Training(Petra, At(16, 5, 1), At(16, 0), session: session);
        // Added at 18:20 with the session's start (the app saved it in the background).
        var ana = Training(Ana, At(18, 20), At(16, 0), session: session);

        var alerts = TrainingAlerts.Find([luka, petra, ana], Day, Croatia);

        Assert.Equal([TrainingAlerts.AddedLateToSession], ReasonsOf(alerts, ana));
        Assert.Empty(ReasonsOf(alerts, luka));
        Assert.Empty(ReasonsOf(alerts, petra));
    }

    [Fact]
    public void A_client_added_while_the_session_runs_is_not_late()
    {
        var session = Guid.NewGuid();
        var luka = Training(Luka, At(16, 0, 20), At(16, 0), session: session);
        // Saved 5 minutes into the session.
        var petra = Training(Petra, At(16, 5), At(16, 0), session: session);

        Assert.False(TrainingAlerts.IsAddedLate(petra, [luka, petra]));
    }

    [Fact]
    public void Only_the_given_day_counts()
    {
        var yesterday = Training(Ana, At(10, 0).AddDays(-1), At(10, 0).AddDays(-1), At(11, 0).AddDays(-1), true);
        var today = Training(Ana, At(10, 0), At(10, 0), At(11, 0), true);

        Assert.Empty(TrainingAlerts.Find([yesterday, today], Day, Croatia));
    }

    [Fact]
    public void The_day_is_the_croatian_day()
    {
        // 23:30 in Croatia is 22:30 UTC the same day, 00:30 the next day is still 23:30 UTC.
        var late = Training(Ana, new DateTimeOffset(2026, 12, 21, 22, 30, 0, TimeSpan.Zero));
        var afterMidnight = Training(Ana, new DateTimeOffset(2026, 12, 21, 23, 30, 0, TimeSpan.Zero));

        Assert.Equal(Day, TrainingAlerts.DayOf(late, Croatia));
        Assert.Equal(Day.AddDays(1), TrainingAlerts.DayOf(afterMidnight, Croatia));
    }

    [Fact]
    public void The_email_lists_every_training_with_why()
    {
        var ivo = Training(Ivo, At(15, 58, 54), completed: true, session: Guid.NewGuid(), byCoach: false);
        var alerts = TrainingAlerts.Find([ivo], Day, Croatia);

        var html = TrainingAlertJob.BuildHtml("Apex Performance: 1 sumnjiv trening", alerts, Croatia);

        Assert.Contains("Ivo", html);
        Assert.Contains("superadmin", html);
        Assert.Contains(ivo.Id.ToString(), html);
        Assert.Contains(TrainingAlerts.Describe(TrainingAlerts.CompletedInSessionWithoutTimes), html);
        Assert.Contains("završen", html);
    }
}

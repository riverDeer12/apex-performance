using ApexPerformance.API.Features.LiveActivities;

namespace ApexPerformance.Tests;

/// <summary>
/// An iPhone registers a training's activity a few seconds after the start push. A training ended,
/// completed or deleted by then ends its activity at once; on 23.12.2026 one started and deleted
/// within seconds kept running on the client's lock screen.
/// </summary>
public class LiveActivityDeletedTrainingTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 23, 22, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_deleted_training_that_was_started_ends_its_activity()
        => Assert.True(LiveActivityTokens.TrainingFinished(Start, null, false, isDeleted: true));

    [Fact]
    public void An_ended_or_completed_training_ends_its_activity()
    {
        Assert.True(LiveActivityTokens.TrainingFinished(Start, Start.AddMinutes(1), false, false));
        Assert.True(LiveActivityTokens.TrainingFinished(Start, null, true, false));
    }

    [Fact]
    public void A_running_training_keeps_it()
        => Assert.False(LiveActivityTokens.TrainingFinished(Start, null, false, false));

    [Fact]
    public void A_training_not_started_yet_keeps_it_even_when_deleted()
        => Assert.False(LiveActivityTokens.TrainingFinished(null, null, false, true));
}

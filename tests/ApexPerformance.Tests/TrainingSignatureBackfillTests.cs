using ApexPerformance.API.Features.Trainings;
using Xunit;
using static ApexPerformance.API.Features.Trainings.TrainingSignatureBackfill;

namespace ApexPerformance.Tests;

public class TrainingSignatureBackfillTests
{
    private static readonly Guid Coach = Guid.NewGuid();
    private static readonly Guid Admin = Guid.NewGuid();
    private static readonly DateTime Day = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 9, 5, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset End = new(2026, 12, 1, 10, 10, 0, TimeSpan.Zero);

    private static HistoryVersion V(int minute, DateTimeOffset? started, DateTimeOffset? ended, bool completed, Guid updatedBy,
        Guid? createdBy = null)
        => new(Day.AddMinutes(minute), started, ended, completed, createdBy ?? Coach, updatedBy);

    [Fact]
    public void Who_saved_the_version_with_the_value_started_ended_and_completed_it()
    {
        var result = Resolve([
            V(0, null, null, false, Coach),
            V(5, Start, null, false, Coach),
            V(70, Start, End, true, Admin)
        ]);

        Assert.Equal(Coach, result.StartedBy);
        Assert.Equal(Admin, result.EndedBy);
        Assert.Equal(Admin, result.CompletedBy);
    }

    [Fact]
    public void A_later_change_of_the_value_counts_not_the_first_one()
    {
        var corrected = Start.AddMinutes(-3);
        var result = Resolve([
            V(5, Start, null, false, Coach),
            V(20, corrected, null, false, Admin),
            V(30, corrected, null, false, Coach) // another change, start kept
        ]);

        Assert.Equal(Admin, result.StartedBy);
    }

    [Fact]
    public void Completed_again_after_being_planned_is_signed_by_the_last_one()
    {
        var result = Resolve([
            V(0, null, null, true, Coach),
            V(10, null, null, false, Coach),
            V(20, null, null, true, Admin)
        ]);

        Assert.Equal(Admin, result.CompletedBy);
    }

    [Fact]
    public void Created_with_the_value_is_signed_by_the_creator()
    {
        var result = Resolve([V(0, Start, End, true, Guid.Empty, createdBy: Coach)]);

        Assert.Equal(Coach, result.StartedBy);
        Assert.Equal(Coach, result.EndedBy);
        Assert.Equal(Coach, result.CompletedBy);
    }

    [Fact]
    public void Unknown_user_and_missing_values_stay_empty()
    {
        Assert.Equal(new Result(null, null, null), Resolve([]));
        Assert.Equal(new Result(null, null, null), Resolve([V(0, null, null, false, Coach)]));
        Assert.Null(Resolve([V(0, Start, null, false, Guid.Empty, createdBy: Guid.Empty)]).StartedBy);
    }

    [Fact]
    public void The_order_of_the_versions_does_not_matter()
    {
        var result = Resolve([
            V(70, Start, End, true, Admin),
            V(5, Start, null, false, Coach),
            V(0, null, null, false, Coach)
        ]);

        Assert.Equal(Coach, result.StartedBy);
        Assert.Equal(Admin, result.EndedBy);
    }
}

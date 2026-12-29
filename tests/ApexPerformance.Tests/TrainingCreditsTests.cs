using ApexPerformance.API.Constants;
using ApexPerformance.API.Features.Trainings;
using ApexPerformance.API.Services.Implementation;

namespace ApexPerformance.Tests;

/// <summary>Which trainings take a client's credit (TrainingCredits.Decide) and the Croatian day they fall on.</summary>
public class TrainingCreditsTests
{
    [Theory]
    [InlineData(ClientPlans.PrivateCoaching, false, 5, false, false, TrainingCreditOutcomes.Taken)]
    [InlineData(ClientPlans.PrivateCoaching, false, 1, false, false, TrainingCreditOutcomes.Taken)]
    [InlineData(ClientPlans.PrivateCoaching, false, 0, false, false, TrainingCreditOutcomes.NoCredits)]
    [InlineData(ClientPlans.PrivateCoaching, false, -1, false, false, TrainingCreditOutcomes.NoCredits)]
    [InlineData(ClientPlans.PrivateCoaching, false, 5, true, false, TrainingCreditOutcomes.AppointmentCharged)]
    [InlineData(ClientPlans.PrivateCoaching, false, 0, true, false, TrainingCreditOutcomes.AppointmentCharged)]
    [InlineData(ClientPlans.PrivateCoaching, false, 5, false, true, TrainingCreditOutcomes.AlreadyTakenToday)]
    [InlineData(ClientPlans.PrivateCoaching, true, 5, false, false, TrainingCreditOutcomes.NotUsed)]
    [InlineData(ClientPlans.OnlineCoaching, false, 5, false, false, TrainingCreditOutcomes.NotUsed)]
    [InlineData(ClientPlans.Membership, false, 5, false, false, TrainingCreditOutcomes.NotUsed)]
    public void Decides_whether_the_training_takes_a_credit(string plan, bool isCoachProfile, int credits,
        bool appointmentCharged, bool creditTaken, string expected)
    {
        Assert.Equal(expected, TrainingCredits.Decide(plan, isCoachProfile, credits, appointmentCharged, creditTaken));
    }

    [Theory]
    // Late evening in UTC is already the next day in Croatia.
    [InlineData("2026-12-29T23:30:00+00:00", "2026-12-30T00:00:00+01:00", "2026-12-31T00:00:00+01:00")]
    [InlineData("2026-12-30T10:00:00+01:00", "2026-12-30T00:00:00+01:00", "2026-12-31T00:00:00+01:00")]
    // Days of the clock change are 23 and 25 hours long.
    [InlineData("2026-03-29T12:00:00+02:00", "2026-03-29T00:00:00+01:00", "2026-03-30T00:00:00+02:00")]
    [InlineData("2026-10-25T12:00:00+01:00", "2026-10-25T00:00:00+02:00", "2026-10-26T00:00:00+01:00")]
    public void Day_is_the_croatian_day(string moment, string from, string to)
    {
        var day = TrainingCredits.Day(DateTimeOffset.Parse(moment), PriceListService.GetCroatianTimeZone());

        Assert.Equal(DateTimeOffset.Parse(from), day.From);
        Assert.Equal(DateTimeOffset.Parse(to), day.To);
    }
}

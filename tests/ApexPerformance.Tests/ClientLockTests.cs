using ApexPerformance.API.Constants;
using ApexPerformance.API.Utilities;

namespace ApexPerformance.Tests;

public class ClientLockTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Individual_trainings_client_without_credits_and_upcoming_training_is_locked(int credits)
    {
        Assert.True(ClientLock.IsLocked(ClientPlans.PrivateCoaching, credits, isCoach: false, hasCoach: true,
            hasUpcomingTraining: false));
    }

    [Fact]
    public void Credits_left_keep_the_client_unlocked()
    {
        Assert.False(ClientLock.IsLocked(ClientPlans.PrivateCoaching, 1, isCoach: false, hasCoach: true,
            hasUpcomingTraining: false));
    }

    [Fact]
    public void Approved_training_still_to_come_is_part_of_the_paid_package()
    {
        Assert.False(ClientLock.IsLocked(ClientPlans.PrivateCoaching, 0, isCoach: false, hasCoach: true,
            hasUpcomingTraining: true));
    }

    [Theory]
    [InlineData(ClientPlans.OnlineCoaching)]
    [InlineData(ClientPlans.Membership)]
    public void Plans_without_credits_are_never_locked(string plan)
    {
        Assert.False(ClientLock.IsLocked(plan, 0, isCoach: false, hasCoach: true, hasUpcomingTraining: false));
    }

    [Fact]
    public void Coach_with_own_client_profile_is_never_locked()
    {
        Assert.False(ClientLock.IsLocked(ClientPlans.PrivateCoaching, 0, isCoach: true, hasCoach: true,
            hasUpcomingTraining: false));
    }

    [Fact]
    public void Client_waiting_for_a_coach_is_not_locked()
    {
        Assert.False(ClientLock.IsLocked(ClientPlans.PrivateCoaching, 0, isCoach: false, hasCoach: false,
            hasUpcomingTraining: false));
    }
}

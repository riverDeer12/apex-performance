using ApexPerformance.API.Constants;

namespace ApexPerformance.API.Utilities;

/// <summary>
/// A client with individual trainings whose package is used up: no credits
/// left and no approved training still to come (credits are taken when an
/// appointment is approved, so a booked training is still part of the paid
/// package). The apps then lock everything but the client's profile, with a
/// message that the rest is available again once the credits are topped up.
/// Online coaching and membership don't use credits, and a coach logged in
/// with their own client profile is never locked.
/// GET api/clients/current-client sends it as IsLocked.
/// </summary>
public static class ClientLock
{
    public static bool IsLocked(string plan, int credits, bool isCoach, bool hasUpcomingTraining) =>
        plan == ClientPlans.PrivateCoaching &&
        credits <= 0 &&
        !isCoach &&
        !hasUpcomingTraining;
}

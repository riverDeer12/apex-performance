using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Features.Clients;
using ApexPerformance.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Trainings;

/// <summary>
/// Administrators see and manage all trainings, coaches only
/// trainings of their clients and clients only their own completed ones.
/// </summary>
public static class TrainingAccess
{
    public static bool IsAdministrator(ICurrentUserService currentUserService)
        => currentUserService.LoggedUserHasRole(UserRoles.SuperAdmin) ||
           currentUserService.LoggedUserHasRole(UserRoles.Administrator);

    public static async Task<IQueryable<Training>> GetVisibleTrainings(ApexPerformanceContext context,
        ICurrentUserService currentUserService, CancellationToken cancellationToken)
    {
        if (IsAdministrator(currentUserService))
            return context.Trainings;

        if (currentUserService.LoggedUserHasRole(UserRoles.Coach))
        {
            var clientIds = await GetCoachClientIds(context, currentUserService, cancellationToken);

            return context.Trainings.Where(x => clientIds.Contains(x.ClientId));
        }

        // A coach in their own client profile plans their own trainings (imported or not), so they
        // see all of them.
        if (await IsCoachInOwnClientProfile(context, currentUserService, cancellationToken))
            return context.Trainings.Where(x => x.Client.UserId == currentUserService.UserId);

        // Clients see trainings in progress (started by the coach) and completed
        // ones, planned trainings are for the coach.
        if (currentUserService.LoggedUserHasRole(UserRoles.Client))
            return context.Trainings.Where(x => x.Client.UserId == currentUserService.UserId &&
                                                (x.IsCompleted || x.StartedAt != null));

        return context.Trainings.Where(_ => false);
    }

    /// <summary>
    /// A coach who logged in with their own client profile: the token has only the client role (as for
    /// any client), but the user is a coach.
    /// </summary>
    public static async Task<bool> IsCoachInOwnClientProfile(ApexPerformanceContext context,
        ICurrentUserService currentUserService, CancellationToken cancellationToken)
        => Features.Profile.ProfileQueries.IsCoachLoggedInAsClient(currentUserService) &&
           await context.Coaches.AnyAsync(x => x.UserId == currentUserService.UserId, cancellationToken);

    public static async Task<bool> CanManageClient(ApexPerformanceContext context,
        ICurrentUserService currentUserService, Guid clientId, CancellationToken cancellationToken)
    {
        // Demo accounts stay apart from real ones (DemoAccounts).
        if (!await DemoAccounts.CanPick(context, currentUserService, [clientId], cancellationToken))
            return false;

        if (IsAdministrator(currentUserService))
            return true;

        if (!currentUserService.LoggedUserHasRole(UserRoles.Coach))
            return false;

        var clientIds = await GetCoachClientIds(context, currentUserService, cancellationToken);

        return clientIds.Contains(clientId);
    }

    /// <summary>
    /// The logged in user is a coach of the client, whatever other roles they have. Only they start,
    /// end and save session trainings: on 21.12.2026 a session of two clients was saved from the
    /// superadmin account, one started and the other completed. Administrators correct trainings on
    /// the web (completion), without times.
    /// </summary>
    public static async Task<bool> IsCoachOfClient(ApexPerformanceContext context,
        ICurrentUserService currentUserService, Guid clientId, CancellationToken cancellationToken)
        => await context.CoachClients.AnyAsync(
            x => x.ClientId == clientId && x.Coach.UserId == currentUserService.UserId, cancellationToken);

    private static async Task<List<Guid>> GetCoachClientIds(ApexPerformanceContext context,
        ICurrentUserService currentUserService, CancellationToken cancellationToken)
        => await context.CoachClients
            .Where(x => x.Coach.UserId == currentUserService.UserId)
            .Select(x => x.ClientId)
            .ToListAsync(cancellationToken);
}

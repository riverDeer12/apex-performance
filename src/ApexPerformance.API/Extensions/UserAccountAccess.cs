using System.Linq.Expressions;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Extensions;

/// <summary>
/// Who may no longer log in. Deleting only marks the rows as deleted, so every login, token
/// and password link checks this. Restoring the user or the profile opens the account again.
/// </summary>
public static class UserAccountAccess
{
    /// <summary>
    /// The user was deleted, or the profile they work with was: a deleted coach (also when
    /// they have their own client profile), or a deleted client who is not a coach.
    /// Administrators keep the login, and users without any profile are not closed.
    /// Coaches and clients have a query filter that hides deleted ones, so queries
    /// with this need IgnoreQueryFilters.
    /// </summary>
    public static readonly Expression<Func<User, bool>> IsClosed = user =>
        user.IsDeleted ||
        (!(user.Administrator != null && !user.Administrator.IsDeleted) &&
         !user.Roles.Any(x => x.Role.Name == UserRoles.SuperAdmin) &&
         ((user.Coach != null && user.Coach.IsDeleted) ||
          (user.Coach == null && user.Client != null && user.Client.IsDeleted)));

    public static Task<bool> IsClosedAsync(ApexPerformanceContext context, Guid userId,
        CancellationToken cancellationToken)
        => context.Users.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.Id == userId)
            .AnyAsync(IsClosed, cancellationToken);

    /// <summary>
    /// Ends all sessions of the user if deleting something closed the account. Called after
    /// the deletion is saved. The sessions stop working even without this (see
    /// <see cref="UserSessionTokenValidation"/>), but they would still be shown as active.
    /// </summary>
    public static async Task EndSessionsIfClosedAsync(ApexPerformanceContext context, Guid userId,
        CancellationToken cancellationToken)
    {
        if (!await IsClosedAsync(context, userId, cancellationToken))
            return;

        await UserSessionRevocation.RevokeSessionsAsync(context, userId, SessionRevokeReasons.Administrator,
            exceptSessionId: null, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
    }
}

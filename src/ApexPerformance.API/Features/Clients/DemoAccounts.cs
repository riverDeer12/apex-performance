using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Clients;

/// <summary>
/// Demo accounts (the App Store and Google Play reviewers' coach and client) are the
/// users whose user name contains "demo", whatever the case. They stay apart from the
/// studio's real work: a demo coach sees and picks only demo clients, everyone else
/// (coaches and administrators) only real ones. Only the super admin sees both, to
/// manage the accounts. A demo client goes only with a demo coach (assignments,
/// appointments, recurring appointments).
/// </summary>
public static class DemoAccounts
{
    public const string Marker = "demo";

    public static bool IsDemo(string? userName)
        => userName?.Contains(Marker, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Demo clients (<paramref name="demo"/> true) or real ones.</summary>
    public static IQueryable<Client> OnSide(this IQueryable<Client> clients, bool demo)
        => demo
            ? clients.Where(x => x.User != null && x.User.UserName.ToLower().Contains(Marker))
            : clients.Where(x => x.User == null || !x.User.UserName.ToLower().Contains(Marker));

    public static async Task<bool> IsDemoUserAsync(ApexPerformanceContext context, Guid userId,
        CancellationToken cancellationToken)
        => IsDemo(await context.Users
            .Where(x => x.Id == userId)
            .Select(x => x.UserName)
            .FirstOrDefaultAsync(cancellationToken));

    /// <summary>The clients the logged-in user may see and pick.</summary>
    public static async Task<IQueryable<Client>> VisibleTo(this IQueryable<Client> clients,
        ApexPerformanceContext context, ICurrentUserService currentUserService, CancellationToken cancellationToken)
    {
        if (currentUserService.LoggedUserHasRole(UserRoles.SuperAdmin))
            return clients;

        return clients.OnSide(await IsDemoUserAsync(context, currentUserService.UserId, cancellationToken));
    }

    /// <summary>All the clients are ones the logged-in user may pick (see <see cref="VisibleTo"/>).</summary>
    public static async Task<bool> CanPick(ApexPerformanceContext context, ICurrentUserService currentUserService,
        IEnumerable<Guid> clientIds, CancellationToken cancellationToken)
    {
        var ids = clientIds.Distinct().ToList();

        if (ids.Count == 0 || currentUserService.LoggedUserHasRole(UserRoles.SuperAdmin))
            return true;

        var demo = await IsDemoUserAsync(context, currentUserService.UserId, cancellationToken);

        return !await context.Clients
            .Where(x => ids.Contains(x.Id))
            .OnSide(!demo)
            .AnyAsync(cancellationToken);
    }

    /// <summary>
    /// The coaches and the clients are all demo accounts or all real ones, whoever is logged in.
    /// </summary>
    public static async Task<bool> SameSide(ApexPerformanceContext context, IEnumerable<Guid> coachIds,
        IEnumerable<Guid> clientIds, CancellationToken cancellationToken)
    {
        var coaches = coachIds.Distinct().ToList();
        var clients = clientIds.Distinct().ToList();

        var names = await context.Coaches
            .Where(x => coaches.Contains(x.Id))
            .Select(x => x.User != null ? x.User.UserName : null)
            .Concat(context.Clients
                .Where(x => clients.Contains(x.Id))
                .Select(x => x.User != null ? x.User.UserName : null))
            .ToListAsync(cancellationToken);

        return names.Select(IsDemo).Distinct().Count() <= 1;
    }
}

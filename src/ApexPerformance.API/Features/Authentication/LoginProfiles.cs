using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Authentication;

/// <summary>
/// A coach can log in as a coach or as a client. As a client the coach uses their own
/// client profile (a Client on the same user account, linked to them as their coach), so
/// their own trainings, trainings from other devices (Apple Health / Health Connect) and
/// personal records work the same as for clients. Users who are not coaches have no choice.
/// Coaches who don't send a profile (older app versions) log in as coaches.
/// </summary>
public static class LoginProfiles
{
    public const string Coach = "Coach";
    public const string Client = "Client";

    /// <summary>Profiles the user can choose from at login; empty when there is no choice.</summary>
    public static IReadOnlyList<string> Available(IEnumerable<string> userRoles)
        => userRoles.Contains(UserRoles.Coach, StringComparer.OrdinalIgnoreCase) ? [Coach, Client] : [];

    /// <summary>
    /// Profile this login uses: null when the user has no choice. Returns false
    /// when the requested profile is not one the user can choose.
    /// </summary>
    public static bool TryResolve(IReadOnlyList<string> available, string? requested, out string? profile)
    {
        profile = null;

        if (available.Count == 0)
            // Only coaches can choose; the client apps may send "Client" for everyone.
            return string.IsNullOrWhiteSpace(requested) ||
                   string.Equals(requested, Client, StringComparison.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(requested))
        {
            profile = Coach;
            return true;
        }

        profile = available.FirstOrDefault(x => string.Equals(x, requested, StringComparison.OrdinalIgnoreCase));

        return profile is not null;
    }

    /// <summary>
    /// Roles in the token: logged in as a client the coach is only a client, so all
    /// the rules for clients apply and none of the staff rights do.
    /// </summary>
    public static List<string> TokenRoles(IEnumerable<string> userRoles, string? profile)
        => profile == Client ? [UserRoles.Client] : userRoles.ToList();

    /// <summary>
    /// The coach's own client profile, created from the coach's data the first time they log
    /// in as a client (restored if it was deleted) and linked to the coach, so in the coach
    /// profile they plan and complete their own trainings like for any of their clients.
    /// Only the coach and the administrators see it: other coaches see only their clients.
    /// </summary>
    public static async Task<Client?> EnsureOwnClientProfile(ApexPerformanceContext context, Guid userId,
        CancellationToken cancellationToken)
    {
        var coach = await context.Coaches.FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);

        if (coach is null)
            return null;

        // UserId is unique on clients, a deleted profile is restored instead of added again.
        var client = await context.Clients.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);

        if (client is null)
        {
            client = new Client
            {
                FirstName = coach.FirstName,
                LastName = coach.LastName,
                Email = coach.Email,
                Phone = coach.Phone,
                Credits = 0,
                UserId = userId,
                // Login is an anonymous request, so the audit fields are set to the user.
                CreatedBy = userId,
                UpdatedBy = userId
            };

            context.Clients.Add(client);
        }
        else if (client.IsDeleted)
        {
            client.IsDeleted = false;
            client.DeletedAt = null;
            client.UpdatedBy = userId;
        }

        var linked = client.Id != Guid.Empty && await context.CoachClients
            .AnyAsync(x => x.CoachId == coach.Id && x.ClientId == client.Id, cancellationToken);

        if (!linked)
            context.CoachClients.Add(new CoachClient { Coach = coach, Client = client });

        await context.SaveChangesAsync(cancellationToken);

        return client;
    }
}

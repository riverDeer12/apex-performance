using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Trainings;

// Who did something to a training. Role: "Coach", "Administrator", "Client" or "Staff" (a user without a
// coach, administrator or client profile, e.g. the superadmin). Name is null when the viewer may not see it.
public record TrainingPersonResponse(string? Name, string Role);

// Who created, started, ended and completed the training (null: not done, or done before 23.12.2026).
public record TrainingSignatureResponse(
    TrainingPersonResponse? CreatedBy,
    TrainingPersonResponse? StartedBy,
    TrainingPersonResponse? EndedBy,
    TrainingPersonResponse? CompletedBy);

/// <summary>
/// Names and roles of the people in trainings' signatures, loaded once per request. Clients see only
/// coaches and clients by name; for administrators and other staff the name is left out (the apps
/// show "Studio"), so the studio's staff stay private.
/// </summary>
public sealed class TrainingPeople
{
    public const string Coach = "Coach";
    public const string Administrator = "Administrator";
    public const string Client = "Client";
    public const string Staff = "Staff";

    public static readonly TrainingPeople None = new(new Dictionary<Guid, TrainingPersonResponse>(), false);

    private readonly IReadOnlyDictionary<Guid, TrainingPersonResponse> _people;
    private readonly bool _forClient;

    public TrainingPeople(IReadOnlyDictionary<Guid, TrainingPersonResponse> people, bool forClient)
    {
        _people = people;
        _forClient = forClient;
    }

    public TrainingPersonResponse? Of(Guid? userId)
    {
        if (userId is not { } id || id == Guid.Empty)
            return null;

        var person = _people.GetValueOrDefault(id) ?? new TrainingPersonResponse(null, Staff);

        return _forClient && person.Role is not (Coach or Client) ? person with { Name = null } : person;
    }

    public TrainingSignatureResponse SignatureOf(Training training) => new(
        Of(training.CreatedBy), Of(training.StartedBy), Of(training.EndedBy), Of(training.CompletedBy));

    public static async Task<TrainingPeople> LoadAsync(ApexPerformanceContext context,
        IEnumerable<Training> trainings, bool forClient, CancellationToken cancellationToken)
    {
        var ids = trainings
            .SelectMany(x => new[] { x.CreatedBy, x.StartedBy ?? Guid.Empty, x.EndedBy ?? Guid.Empty, x.CompletedBy ?? Guid.Empty })
            .Where(x => x != Guid.Empty)
            .Distinct()
            .ToList();

        var people = new Dictionary<Guid, TrainingPersonResponse>();
        if (ids.Count == 0)
            return new TrainingPeople(people, forClient);

        foreach (var user in await context.Users.AsNoTracking().Where(x => ids.Contains(x.Id))
                     .Select(x => new { x.Id, x.UserName }).ToListAsync(cancellationToken))
            people[user.Id] = new TrainingPersonResponse(user.UserName, Staff);

        foreach (var client in await context.Clients.AsNoTracking().Where(x => ids.Contains(x.UserId))
                     .Select(x => new { x.UserId, Name = x.FirstName + " " + x.LastName }).ToListAsync(cancellationToken))
            people[client.UserId] = new TrainingPersonResponse(client.Name, Client);

        foreach (var admin in await context.Administrators.AsNoTracking().Where(x => ids.Contains(x.UserId))
                     .Select(x => new { x.UserId, Name = x.FirstName + " " + x.LastName }).ToListAsync(cancellationToken))
            people[admin.UserId] = new TrainingPersonResponse(admin.Name, Administrator);

        // A coach who is also an administrator, or has a client profile, signs as the coach.
        foreach (var coach in await context.Coaches.AsNoTracking().Where(x => ids.Contains(x.UserId))
                     .Select(x => new { x.UserId, Name = x.FirstName + " " + x.LastName }).ToListAsync(cancellationToken))
            people[coach.UserId] = new TrainingPersonResponse(coach.Name, Coach);

        return new TrainingPeople(people, forClient);
    }
}

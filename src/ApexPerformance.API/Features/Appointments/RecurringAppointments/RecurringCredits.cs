using ApexPerformance.API.Database.Entities;

namespace ApexPerformance.API.Features.Appointments.RecurringAppointments;

/// <summary>
/// Who of a recurring appointment's clients gets next week's appointment: those with a credit left
/// (one appointment takes one credit). No database here, so it is unit tested.
/// </summary>
public static class RecurringCredits
{
    public static (List<Client> WithCredits, List<Client> WithoutCredits) Split(
        IReadOnlyCollection<Client> clients, IReadOnlyDictionary<Guid, int> creditsLeft)
    {
        bool HasCredit(Client client) => (creditsLeft.TryGetValue(client.Id, out var left) ? left : client.Credits) > 0;

        return (clients.Where(HasCredit).ToList(), clients.Where(x => !HasCredit(x)).ToList());
    }
}

using ApexPerformance.API.Database.Entities;

namespace ApexPerformance.API.Services.Interfaces;

public interface IClientService
{
    /// <summary>
    /// Add clients new credit by amount.
    /// </summary>
    /// <param name="clients"></param>
    /// <param name="amount"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    Task AddClientsCredits(List<Client> clients, int amount, CancellationToken cancellationToken);
    
    /// <summary>
    /// Remove clients' credit by amount.
    /// </summary>
    /// <param name="clients"></param>
    /// <param name="amount"></param>
    /// <param name="cancellationToken"></param>
    /// <returns>The clients left with one credit: pass them to <see cref="NotifyLowCredits"/> once the
    /// change is committed.</returns>
    Task<List<Client>> RemoveClientsCredits(List<Client> clients, int amount, CancellationToken cancellationToken);

    /// <summary>
    /// The low credits email and push to the clients <see cref="RemoveClientsCredits"/> returned.
    /// Call it after the transaction is committed, so nobody is told about credits that were not taken.
    /// </summary>
    void NotifyLowCredits(List<Client> lowCreditClients);
    
    /// <summary>
    /// The clients on the appointment (its ClientAppointments), without deleted clients. Also works
    /// for a soft-deleted appointment: its ClientAppointments stay.
    /// </summary>
    /// <param name="appointmentId">ID of selected appointment.</param>
    /// <param name="cancellationToken">Value of a cancellation token.</param>
    /// <returns></returns>
    Task<List<Client>> GetClientsByAppointmentId(Guid appointmentId, CancellationToken cancellationToken);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="client">Selected client</param>
    /// <param name="coachesIds">Coaches that need to be updated.</param>
    /// <param name="cancellationToken">Value of a cancellation token.</param>
    /// <returns></returns>
    Task UpdateClientCoaches(Client client, List<Guid> coachesIds, CancellationToken cancellationToken);
}
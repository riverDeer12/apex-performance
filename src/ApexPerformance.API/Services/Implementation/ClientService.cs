using ApexPerformance.API.BackgroundJobs;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Services.Interfaces;
using ApexPerformance.API.Utilities;
using EFCore.BulkExtensions;
using FastEndpoints;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Services.Implementation;

public class ClientService : IClientService
{
    private readonly ApexPerformanceContext _context;
    private readonly IEmailService _emailService;
    
    public ClientService(ApexPerformanceContext context, IEmailService emailService)
    {
        _context = context;
        _emailService = emailService;
    }

    public async Task AddClientsCredits(List<Client> clients, int amount, CancellationToken cancellationToken)
    {
        await ChangeCredits(clients, amount, cancellationToken);
    }

    public async Task<List<Client>> RemoveClientsCredits(List<Client> clients, int amount,
        CancellationToken cancellationToken)
    {
        var changed = await ChangeCredits(clients, -amount, cancellationToken);

        // Not told here: in a transaction the credits are not committed yet (see NotifyLowCredits).
        return changed.Where(x => x.Credits == 1).ToList();
    }

    /// <summary>
    /// Credits counted from what the database has now, not from when the client was loaded: two
    /// changes at once (through two appointments, or the schedule and a cancelation) each count the
    /// other in. Never below zero: taking more than the client has changes nothing and fails with
    /// <see cref="ErrorCodes.NotEnoughCredits"/>. Callers in an appointment's transaction already hold
    /// the clients' locks (<see cref="AppointmentLock"/>); the others take them here, with their own
    /// transaction. Saved through SaveChanges, so the audit log keeps the change.
    /// </summary>
    private async Task<List<Client>> ChangeCredits(List<Client> clients, int amountEach,
        CancellationToken cancellationToken)
    {
        // A client listed twice (two appointments) changes twice.
        var changes = clients
            .GroupBy(x => x.Id)
            .Select(group => (Client: group.First(), Change: amountEach * group.Count()))
            .ToList();

        if (changes.Count == 0)
            return [];

        var ids = changes.Select(x => x.Client.Id).ToList();

        await using var clientsLock = _context.Database.CurrentTransaction is null
            ? await AppointmentLock.BeginForClientsAsync(_context, ids, cancellationToken)
            : null;

        var current = _context.Database.IsRelational()
            ? await _context.Clients
                .AsNoTracking()
                .Where(x => ids.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.Credits, cancellationToken)
            : changes.ToDictionary(x => x.Client.Id, x => x.Client.Credits);

        if (changes.Any(x => current[x.Client.Id] + x.Change < 0))
            throw new ValidationFailureException(
                [new ValidationFailure("GeneralErrors", ErrorCodes.NotEnoughCredits)],
                "The client does not have enough credits.");

        foreach (var (client, change) in changes)
            client.Credits = current[client.Id] + change;

        _context.Clients.UpdateRange(changes.Select(x => x.Client));

        var result = await _context.SaveChangesAsync(cancellationToken);

        if (result == 0)
            throw new Exception(ErrorCodes.SavingError);

        if (clientsLock is not null)
            await clientsLock.CommitAsync(cancellationToken);

        return changes.Select(x => x.Client).ToList();
    }

    public void NotifyLowCredits(List<Client> lowCreditClients)
    {
        foreach (var client in lowCreditClients)
            _emailService.SendLowCreditsAlertEmail(client);

        // The same reminder as the email as a push.
        foreach (var userId in lowCreditClients.Select(x => x.UserId).Distinct())
            PackageReminderJob.Enqueue(userId, 1);
    }

    public async Task<List<Client>> GetClientsByAppointmentId(Guid appointmentId, CancellationToken cancellationToken)
    {
        var clientsIds = await _context.ClientAppointments
            .Where(x => x.AppointmentId == appointmentId)
            .Select(x => x.AppointmentId)
            .ToListAsync(cancellationToken: cancellationToken);

        return await _context.Clients.Where(x => clientsIds
            .Contains(x.Id)).ToListAsync(cancellationToken: cancellationToken);
    }

    public async Task UpdateClientCoaches(Client client, List<Guid> coachesIds, CancellationToken cancellationToken)
    {
        if (coachesIds.Count == 0) return;
        
        await _context.CoachClients
            .Where(coachClient => coachClient.ClientId == client.Id)
            .ExecuteDeleteAsync(cancellationToken);

        var coaches = await _context.Coaches
            .Where(x => coachesIds.Contains(x.Id))
            .ToListAsync(cancellationToken);

        var clientCoaches = coaches
            .Select(coach => new CoachClient
            {
                Client = client,
                ClientId = client.Id,
                CoachId = coach.Id,
                Coach = coach
            }).ToList();

        await _context.BulkInsertOrUpdateAsync(clientCoaches, cancellationToken: cancellationToken);
    }
}
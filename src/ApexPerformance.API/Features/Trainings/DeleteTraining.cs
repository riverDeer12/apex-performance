using ApexPerformance.API.BackgroundJobs;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Services.Interfaces;
using ApexPerformance.API.Utilities;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Trainings;

// CreditReturned: the credit the training took (TrainingCredits) was given back to the client (since 29.12.2026).
public record DeleteTrainingResponse(Guid Id, bool CreditReturned = false);

public class DeleteTrainingEndpoint : EndpointWithoutRequest<DeleteTrainingResponse>
{
    private readonly ApexPerformanceContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly IPersonalRecordService _personalRecordService;
    private readonly IClientService _clientService;

    public DeleteTrainingEndpoint(ApexPerformanceContext context, ICurrentUserService currentUserService,
        IPersonalRecordService personalRecordService, IClientService clientService)
    {
        _context = context;
        _currentUserService = currentUserService;
        _personalRecordService = personalRecordService;
        _clientService = clientService;
    }

    public override void Configure()
    {
        Delete("api/trainings/{id}");
        Roles(UserRoles.SuperAdmin, UserRoles.Administrator, UserRoles.Coach);
        Options(x => x.WithTags("Trainings"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var trainingId = Route<Guid>("id", isRequired: true);

        var training = await (await TrainingAccess.GetVisibleTrainings(_context, _currentUserService,
                cancellationToken))
            .FirstOrDefaultAsync(x => x.Id == trainingId, cancellationToken);

        if (training is null)
            ThrowError(ErrorCodes.NotFound);

        // Under the client's lock and read again after it: two deletes at once give the credit back once.
        await using var transaction = await AppointmentLock.BeginForClientsAsync(_context, [training.ClientId],
            cancellationToken);

        var current = await _context.Trainings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(x => x.Id == training.Id)
            .Select(x => new { x.IsDeleted, x.CreditTaken })
            .FirstAsync(cancellationToken);

        if (current.IsDeleted)
            ThrowError(ErrorCodes.NotFound);

        var creditReturned = current.CreditTaken;

        training.CreditTaken = false;
        training.Delete();

        var result = await _context.SaveChangesAsync(cancellationToken);

        if (result == 0)
            ThrowError(ErrorCodes.SavingError);

        if (creditReturned)
        {
            var client = await _context.Clients.FirstAsync(x => x.Id == training.ClientId, cancellationToken);

            await _clientService.AddClientsCredits([client], 1, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        await _personalRecordService.RecalculateForClientsAsync([training.ClientId], cancellationToken);

        // A deleted training leaves the lock screens.
        if (training.StartedAt is not null)
            LiveActivityPushJob.Enqueue(training.Id, wasRunning: true, training.StartedAt);

        await SendAsync(new DeleteTrainingResponse(training.Id, creditReturned), cancellation: cancellationToken);
    }
}

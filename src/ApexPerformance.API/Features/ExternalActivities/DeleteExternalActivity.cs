using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.ExternalActivities;

public record DeleteExternalActivityResponse(Guid Id);

/// <summary>
/// The client removes one of their own activities from Apex (it stays in Apple Health / Health Connect).
/// </summary>
public class DeleteExternalActivityEndpoint : EndpointWithoutRequest<DeleteExternalActivityResponse>
{
    private readonly ApexPerformanceContext _context;
    private readonly ICurrentUserService _currentUserService;

    public DeleteExternalActivityEndpoint(ApexPerformanceContext context, ICurrentUserService currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public override void Configure()
    {
        Delete("api/external-activities/{id}");
        Roles(UserRoles.Client);
        Options(x => x.WithTags("ExternalActivities"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var id = Route<Guid>("id", isRequired: true);

        var activity = await _context.ExternalActivities
            .FirstOrDefaultAsync(x => x.Id == id && x.Client.UserId == _currentUserService.UserId,
                cancellationToken);

        if (activity is null)
            ThrowError(ErrorCodes.NotFound);

        _context.ExternalActivities.Remove(activity);
        await _context.SaveChangesAsync(cancellationToken);

        await SendAsync(new DeleteExternalActivityResponse(id), cancellation: cancellationToken);
    }
}

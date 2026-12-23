using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Extensions;
using ApexPerformance.API.Features.Trainings;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Clients;

public record DeleteClientResponse(Guid Id);

public class DeleteClientEndpoint : EndpointWithoutRequest<DeleteClientResponse>
{
    private readonly ApexPerformanceContext _context;

    public DeleteClientEndpoint(ApexPerformanceContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Delete("api/clients/{id}");
        Roles(StaffAccess.Roles);
        Permissions(UserPermissions.CanDeleteClient);
        Options(x => x.WithTags("Clients"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var clientId = Route<Guid>("id", isRequired: true);

        var client =
            await _context.Clients
                .FirstOrDefaultAsync(x => x.Id == clientId, cancellationToken: cancellationToken);

        if (client is null ||
            !await TrainingAccess.CanManageClient(_context, Resolve<ICurrentUserService>(), client.Id,
                cancellationToken))
            ThrowError(ErrorCodes.NotFound);

        client.Delete();

        _context.Clients.Update(client);

        var result = await _context.SaveChangesAsync(cancellationToken);

        if (result == 0)
            ThrowError(ErrorCodes.SavingError);

        await UserAccountAccess.EndSessionsIfClosedAsync(_context, client.UserId, cancellationToken);

        await SendAsync(new DeleteClientResponse(client.Id),
            cancellation: cancellationToken);
    }
}
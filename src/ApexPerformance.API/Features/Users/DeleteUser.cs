using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Extensions;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Users;

public sealed record DeleteUserResponse(Guid Id, string Username);

public class DeleteUserEndpoint : EndpointWithoutRequest<DeleteUserResponse>
{
    private readonly ApexPerformanceContext _context;

    private readonly ICurrentUserService _currentUserService;

    public DeleteUserEndpoint(ApexPerformanceContext context, ICurrentUserService currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public override void Configure()
    {
        Delete("api/users/{id}");
        Roles(UserRoles.SuperAdmin);
        Options(x => x.WithTags("Users"));
    }
    
    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var userId = Route<Guid>("id", isRequired: true);

        // A deleted user can't log in and nothing in the apps restores them,
        // so the last super admin could lock everyone out.
        if (userId == _currentUserService.UserId)
            ThrowError(ErrorCodes.UnauthorizedAction);

        var user = await _context.Users
            .FirstOrDefaultAsync(x => x.Id == userId, cancellationToken: cancellationToken);

        if (user == null)
            ThrowError(ErrorCodes.NotFound);
        
        user.Delete();

        _context.Users.Update(user);
        
        var result = await _context.SaveChangesAsync(cancellationToken);
        
        if(result == 0)
            ThrowError(ErrorCodes.SavingError);

        await UserAccountAccess.EndSessionsIfClosedAsync(_context, user.Id, cancellationToken);

        await SendAsync(new DeleteUserResponse(user.Id, user.UserName), cancellation: cancellationToken);
    }
}
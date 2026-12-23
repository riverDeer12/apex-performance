using ApexPerformance.API.Features.Profile;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Services.Interfaces;
using ApexPerformance.API.Shared.DataTransferObjects;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Clients;

public class GetClientsByCoachIdEndpoint : EndpointWithoutRequest<List<PersonDataDto>>
{
    private readonly ApexPerformanceContext _context;
    private readonly ICurrentUserService _currentUserService;

    public GetClientsByCoachIdEndpoint(ApexPerformanceContext context, ICurrentUserService currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public override void Configure()
    {
        Get("api/clients/coach/{id}");
        Roles(UserRoles.SuperAdmin, UserRoles.Administrator, UserRoles.Coach);
        Options(x => x.WithTags("Clients"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var coachId = Route<Guid>("id", isRequired: true);

        var coach = await _context.Coaches.FirstOrDefaultAsync(x => x.Id == coachId,
            cancellationToken: cancellationToken);

        if (coach is null)
            ThrowError(ErrorCodes.NotFound);

        var visibleClients = await _context.CoachClients
            .Where(x => x.CoachId == coachId)
            .Select(x => x.Client)
            .WithActiveUserAccount()
            .VisibleTo(_context, _currentUserService, cancellationToken);

        var coachClients = await visibleClients
            .ToListAsync(cancellationToken: cancellationToken);

        var pictures = await UserPictures.LoadAsync(_context, coachClients.Select(x => x.UserId), cancellationToken);

        await SendAsync(coachClients.Select(x =>
                new PersonDataDto(x.Id, x.FirstName, x.LastName, x.FullName,
                    PictureUrl: pictures.UrlFor(x.UserId))).ToList(),
            cancellation: cancellationToken);
    }
}
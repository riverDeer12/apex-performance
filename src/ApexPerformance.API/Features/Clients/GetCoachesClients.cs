using ApexPerformance.API.Features.Profile;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Services.Interfaces;
using ApexPerformance.API.Shared.DataTransferObjects;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Clients;

public record GetCoachesClientsRequest(List<Guid> Coaches);

public class GetCoachesClientsEndpoint : Endpoint<GetCoachesClientsRequest, List<PersonDataDto>>
{
    private readonly ApexPerformanceContext _context;
    private readonly ICurrentUserService _currentUserService;

    public GetCoachesClientsEndpoint(ApexPerformanceContext context, ICurrentUserService currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public override void Configure()
    {
        Post("api/clients/coaches");
        Permissions(UserPermissions.CanGetClients);
        Options(x => x.WithTags("Clients"));
    }

    public override async Task HandleAsync(GetCoachesClientsRequest request, CancellationToken cancellationToken)
    {
        var coaches = _context.Coaches
            .Where(x => request.Coaches.Contains(x.Id))
            .Select(x => x.Id)
            .ToList();

        if (coaches.Count == 0)
        {
            await SendAsync([], cancellation: cancellationToken);
            return;
        }

        var visibleClients = await _context.CoachClients
            .Where(x => coaches.Contains(x.CoachId))
            .Select(x => x.Client)
            .WithActiveUserAccount()
            .VisibleTo(_context, _currentUserService, cancellationToken);

        var relatedClients = await visibleClients
            .ToListAsync(cancellationToken: cancellationToken);

        if (relatedClients.Count == 0)
        {
            await SendAsync([], cancellation: cancellationToken);
            return;
        }

        var pictures = await UserPictures.LoadAsync(_context, relatedClients.Select(x => x.UserId), cancellationToken);

        await SendAsync(relatedClients.Select(x =>
                    new PersonDataDto(x.Id, x.FirstName, x.LastName, x.FullName,
                        PictureUrl: pictures.UrlFor(x.UserId)))
                .ToList(),
            cancellation: cancellationToken);
    }
}
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Features.Trainings;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Clients;

/// <summary>
/// Sends the credentials email again (a new link for setting the password), for a client
/// whose link expired or who lost the email. Older links stay valid until they expire.
/// A coach may send it only to their own clients.
/// </summary>
public class SendClientCredentialsEndpoint : EndpointWithoutRequest
{
    private readonly ApexPerformanceContext _context;
    private readonly IEmailService _emailService;
    private readonly IAuthenticationService _authenticationService;

    public SendClientCredentialsEndpoint(ApexPerformanceContext context, IEmailService emailService,
        IAuthenticationService authenticationService)
    {
        _context = context;
        _emailService = emailService;
        _authenticationService = authenticationService;
    }

    public override void Configure()
    {
        Post("api/clients/{id}/send-credentials");
        Roles(StaffAccess.Roles);
        Permissions(UserPermissions.CanUpdateClient);
        Options(x => x.WithTags("Clients"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var clientId = Route<Guid>("id", isRequired: true);

        var client = await _context.Clients
            .FirstOrDefaultAsync(x => x.Id == clientId, cancellationToken: cancellationToken);

        if (client is null || client.IsDeleted ||
            !await TrainingAccess.CanManageClient(_context, Resolve<ICurrentUserService>(), client.Id,
                cancellationToken))
            ThrowError(ErrorCodes.NotFound);

        BackgroundJob.Enqueue(() => SendCredentialsEmail(client.Id));

        await SendNoContentAsync(cancellationToken);
    }

    public async Task SendCredentialsEmail(Guid clientId)
    {
        var client = await _context.Clients
            .Include(x => x.User)
            .SingleAsync(x => x.Id == clientId);

        var token = _authenticationService.GenerateSetPasswordToken(client.User!,
            TimeSpan.FromHours(AuthenticationSettings.SetPasswordLinkValidHours));

        _emailService.SendCredentialsEmail(client.User!, token, AuthenticationSettings.SetPasswordLinkValidHours);
    }
}

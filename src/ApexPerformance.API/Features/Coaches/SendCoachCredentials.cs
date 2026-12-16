using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Coaches;

/// <summary>
/// Sends the credentials email again (a new link for setting the password), for a coach
/// whose link expired or who lost the email. Older links stay valid until they expire.
/// </summary>
public class SendCoachCredentialsEndpoint : EndpointWithoutRequest
{
    private readonly ApexPerformanceContext _context;
    private readonly IEmailService _emailService;
    private readonly IAuthenticationService _authenticationService;

    public SendCoachCredentialsEndpoint(ApexPerformanceContext context, IEmailService emailService,
        IAuthenticationService authenticationService)
    {
        _context = context;
        _emailService = emailService;
        _authenticationService = authenticationService;
    }

    public override void Configure()
    {
        Post("api/coaches/{id}/send-credentials");
        Roles([UserRoles.SuperAdmin, UserRoles.Administrator]);
        Options(x => x.WithTags("Coaches"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var coachId = Route<Guid>("id", isRequired: true);

        var coach = await _context.Coaches
            .FirstOrDefaultAsync(x => x.Id == coachId, cancellationToken: cancellationToken);

        if (coach is null || coach.IsDeleted)
            ThrowError(ErrorCodes.NotFound);

        BackgroundJob.Enqueue(() => SendCredentialsEmail(coach.Id));

        await SendNoContentAsync(cancellationToken);
    }

    public async Task SendCredentialsEmail(Guid coachId)
    {
        var coach = await _context.Coaches
            .Include(x => x.User)
            .SingleAsync(x => x.Id == coachId);

        var token = _authenticationService.GenerateSetPasswordToken(coach.User!,
            TimeSpan.FromHours(AuthenticationSettings.SetPasswordLinkValidHours));

        _emailService.SendCredentialsEmail(coach.User!, token, AuthenticationSettings.SetPasswordLinkValidHours);
    }
}

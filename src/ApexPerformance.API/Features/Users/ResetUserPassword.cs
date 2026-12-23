using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Extensions;
using ApexPerformance.API.Services;
using ApexPerformance.API.Services.Interfaces;
using ApexPerformance.API.Shared.DataTransferObjects;
using FastEndpoints;
using FluentValidation;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Users;

public record ResetUserPasswordRequest(
    string NewPassword
);

public class ResetUserPasswordEndpoint : Endpoint<ResetUserPasswordRequest, StatusResponse>
{
    private readonly ICurrentUserService _currentUserService;
    private readonly ApexPerformanceContext _context;
    private readonly IEmailService _emailService;

    public ResetUserPasswordEndpoint(ICurrentUserService currentUserService, ApexPerformanceContext context,
        IEmailService emailService)
    {
        _currentUserService = currentUserService;
        _context = context;
        _emailService = emailService;
    }

    public override void Configure()
    {
        Post("api/users/reset-password");
        Options(x => x.WithTags("Users"));
    }

    public override async Task HandleAsync(ResetUserPasswordRequest request, CancellationToken cancellationToken)
    {
        var user = await _context.Users
            .FirstOrDefaultAsync(x => x.Id == _currentUserService.UserId, cancellationToken);

        if (user is null)
            ThrowError(ErrorCodes.NotFound);

        user.Password = Database.Entities.User.HashPassword(request.NewPassword);

        // Setting a password from the emailed link
        // proves that the user owns the email address.
        user.EmailConfirmed = true;

        _context.Users.Update(user);

        // Saved together with the password: whoever knew the old one is logged out.
        await UserSessionRevocation.RevokeOtherSessionsAsync(_context, user.Id, HttpContext.User, cancellationToken);

        var result = await _context.SaveChangesAsync(cancellationToken);

        if (result == 0)
            ThrowError(ErrorCodes.SavingError);

        BackgroundJob.Enqueue(() => SendResetPasswordEmail(user.Id));

        await SendAsync(new StatusResponse(user.Id, true), cancellation: cancellationToken);
    }

    public async Task SendResetPasswordEmail(Guid userId)
    {
        var user = await _context.Users.SingleAsync(x => x.Id == userId);

        _emailService.SendResetPasswordEmail(user);
    }
}

public sealed class ResetPasswordValidator : Validator<ResetUserPasswordRequest>
{
    public ResetPasswordValidator()
    {
        RuleFor(x => x.NewPassword).Cascade(CascadeMode.Stop).NotEmpty().WithMessage(ErrorCodes.Required)
            .MinimumLength(AuthenticationSettings.MinPasswordLength).WithMessage(ErrorCodes.PasswordTooShort)
            .MaximumLength(200).WithMessage(ErrorCodes.NotValid);
    }
}
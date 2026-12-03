using ApexPerformance.API.Constants;
using ApexPerformance.API.Extensions;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using FluentValidation;

namespace ApexPerformance.API.Features.Inquiries;

public record SendInquiryRequest(
    // InquiryPrograms value: "OnlineCoaching" or "PrivateCoaching".
    string Program,
    string Name,
    string Email,
    string? Phone,
    string Message,
    // Hidden field of the form; people leave it empty, spam scripts fill it in.
    string? Website);

public static class InquiryPrograms
{
    public const string OnlineCoaching = nameof(OnlineCoaching);
    public const string PrivateCoaching = nameof(PrivateCoaching);

    public static readonly string[] All = [OnlineCoaching, PrivateCoaching];

    public static string Name(string program) => program == OnlineCoaching ? "Online coaching" : "Private coaching";
}

/// <summary>
/// Inquiry for online or private coaching from the landing page of the web app. It is sent
/// to the studio's email ("Inquiries:Email", gabriel@apex-performance.fit by default);
/// replying answers the visitor.
/// </summary>
public class SendInquiryEndpoint : Endpoint<SendInquiryRequest>
{
    // Also gets the new web registrations (RegisterUser).
    public const string DefaultEmail = "gabriel@apex-performance.fit";

    private readonly IEmailService _emailService;
    private readonly IConfiguration _configuration;
    private readonly ILogger<SendInquiryEndpoint> _logger;

    public SendInquiryEndpoint(IEmailService emailService, IConfiguration configuration,
        ILogger<SendInquiryEndpoint> logger)
    {
        _emailService = emailService;
        _configuration = configuration;
        _logger = logger;
    }

    public override void Configure()
    {
        Post("api/inquiries");
        AllowAnonymous();
        Options(x => x.WithTags("Inquiries").RequireRateLimiting(RateLimiting.Inquiries));
    }

    public override async Task HandleAsync(SendInquiryRequest request, CancellationToken cancellationToken)
    {
        // Looks sent to the script, nothing is sent.
        if (!string.IsNullOrWhiteSpace(request.Website))
        {
            _logger.LogInformation("Inquiry with the hidden field filled in was ignored.");
            await SendNoContentAsync(cancellationToken);
            return;
        }

        var to = _configuration["Inquiries:Email"] is { Length: > 0 } email ? email : DefaultEmail;

        try
        {
            _emailService.SendInquiryEmail(to, InquiryPrograms.Name(request.Program), request.Name.Trim(),
                request.Email.Trim(), string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim(),
                request.Message.Trim());
        }
        catch (Exception ex)
        {
            // Logged as an error (an alert email goes to the administrator); the page asks to try again.
            _logger.LogError(ex, "Inquiry from {Email} for {Program} could not be sent.", request.Email.Trim(),
                request.Program);
            await SendAsync(new { message = "Inquiry not sent." }, StatusCodes.Status503ServiceUnavailable,
                cancellationToken);
            return;
        }

        await SendNoContentAsync(cancellationToken);
    }
}

public sealed class SendInquiryValidator : Validator<SendInquiryRequest>
{
    public SendInquiryValidator()
    {
        RuleFor(x => x.Program).Must(x => InquiryPrograms.All.Contains(x)).WithMessage(ErrorCodes.NotValid);
        RuleFor(x => x.Name).NotEmpty().WithMessage(ErrorCodes.Required)
            .MaximumLength(100).WithMessage(ErrorCodes.NotValid);
        RuleFor(x => x.Email).NotEmpty().WithMessage(ErrorCodes.Required)
            .MaximumLength(200).WithMessage(ErrorCodes.NotValid)
            .EmailAddress().WithMessage(ErrorCodes.NotValid);
        RuleFor(x => x.Phone).MaximumLength(40).WithMessage(ErrorCodes.NotValid);
        RuleFor(x => x.Message).NotEmpty().WithMessage(ErrorCodes.Required)
            .MaximumLength(4000).WithMessage(ErrorCodes.NotValid);
    }
}

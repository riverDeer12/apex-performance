using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Features.Clients;
using ApexPerformance.API.Features.Trainings;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.FunctionalMovementScreens;

public record UpdateFunctionalMovementScreenRequest(
    Guid Client,
    string DeepSquat,
    string HurdleStep,
    string InLineLunge,
    string ActiveStraightLegRaise,
    string TrunkStabilityPushUp,
    string RotaryStability,
    string ShoulderMobility,
    string XTest,
    string? Description
);

public class UpdateFunctionalMovementScreenEndpoint : Endpoint<UpdateFunctionalMovementScreenRequest, int>
{
    private readonly ApexPerformanceContext _context;

    public UpdateFunctionalMovementScreenEndpoint(ApexPerformanceContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Put("api/functional-movement-screens/{id}");
        Roles(UserRoles.SuperAdmin, UserRoles.Administrator, UserRoles.Coach);
        Options(x => x.WithTags("FunctionalMovementScreens"));
    }

    public override async Task HandleAsync(UpdateFunctionalMovementScreenRequest request,
        CancellationToken cancellationToken)
    {
        var functionalMovementScreenId = Route<Guid>("id", isRequired: true);

        var functionalMovementScreen = await _context.FunctionalMovementScreens
            .FirstOrDefaultAsync(x => x.Id == functionalMovementScreenId,
                cancellationToken: cancellationToken);

        if (functionalMovementScreen is null ||
            !await TrainingAccess.CanManageClient(_context, Resolve<ICurrentUserService>(), functionalMovementScreen.ClientId, cancellationToken))
            ThrowError(ErrorCodes.NotFound);
        
        var client = await _context.Clients
            .SingleAsync(x => x.Id == request.Client, cancellationToken: cancellationToken);

        // Moving it to another client needs that client to be the coach's too.
        if (client.Id != functionalMovementScreen.ClientId &&
            !await TrainingAccess.CanManageClient(_context, Resolve<ICurrentUserService>(), client.Id,
                cancellationToken))
            ThrowError(ErrorCodes.NotFound);

        functionalMovementScreen.DeepSquat = request.DeepSquat;
        functionalMovementScreen.HurdleStep = request.HurdleStep;
        functionalMovementScreen.InLineLunge = request.InLineLunge;
        functionalMovementScreen.ActiveStraightLegRaise = request.ActiveStraightLegRaise;
        functionalMovementScreen.TrunkStabilityPushUp = request.TrunkStabilityPushUp;
        functionalMovementScreen.RotaryStability = request.RotaryStability;
        functionalMovementScreen.ShoulderMobility = request.ShoulderMobility;
        functionalMovementScreen.XTest = request.XTest;
        functionalMovementScreen.Description =
            string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        functionalMovementScreen.Client = client;
        functionalMovementScreen.ClientId = client.Id;

        _context.FunctionalMovementScreens.Update(functionalMovementScreen);

        var result = await _context.SaveChangesAsync(cancellationToken: cancellationToken);

        if (result == 0)
            ThrowError(ErrorCodes.SavingError);

        await SendAsync(StatusCodes.Status200OK, cancellation: cancellationToken);
    }
}

public sealed class UpdateFunctionalMovementScreenValidator
    : Validator<UpdateFunctionalMovementScreenRequest>
{
    public UpdateFunctionalMovementScreenValidator()
    {
        RuleFor(x => x.Client)
            .NotEmpty().WithMessage(ErrorCodes.Required)
            .MustAsync((id, cancellationToken)
                =>
            {
                var db = Resolve<ApexPerformanceContext>();
                return db.Clients.AnyAsync(client => client.Id == id, cancellationToken);
            })
            .WithMessage(ErrorCodes.NotFound);

        RuleFor(x => x.DeepSquat).NotEmpty().WithMessage(ErrorCodes.Required);
        RuleFor(x => x.HurdleStep).NotEmpty().WithMessage(ErrorCodes.Required);
        RuleFor(x => x.InLineLunge).NotEmpty().WithMessage(ErrorCodes.Required);
        RuleFor(x => x.ActiveStraightLegRaise).NotEmpty().WithMessage(ErrorCodes.Required);
        RuleFor(x => x.TrunkStabilityPushUp).NotEmpty().WithMessage(ErrorCodes.Required);
        RuleFor(x => x.RotaryStability).NotEmpty().WithMessage(ErrorCodes.Required);
        RuleFor(x => x.ShoulderMobility).NotEmpty().WithMessage(ErrorCodes.Required);
        RuleFor(x => x.XTest).NotEmpty().WithMessage(ErrorCodes.Required)
            .MaximumLength(50).WithMessage(ErrorCodes.NotValid);
        RuleFor(x => x.Description).MaximumLength(2000).WithMessage(ErrorCodes.NotValid);
    }
}
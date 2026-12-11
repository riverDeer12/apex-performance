using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Features.Clients;
using ApexPerformance.API.Features.Trainings;
using ApexPerformance.API.Services.Interfaces;
using ApexPerformance.API.Shared.DataTransferObjects;
using FastEndpoints;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.BodyMeasurements;

public record UpdateBodyMeasurementRequest(
    // Existing height is kept when not given.
    decimal? Height,
    decimal Weight,
    decimal Shoulders,
    decimal Chest,
    decimal UpperArm,
    decimal Waist,
    decimal Thigh,
    decimal Calves,
    decimal Glutes
);

public class UpdateBodyMeasurementEndpoint : Endpoint<UpdateBodyMeasurementRequest, StatusResponse>
{
    private readonly ApexPerformanceContext _context;

    public UpdateBodyMeasurementEndpoint(ApexPerformanceContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Put("api/body-measurements/{id}");
        Roles(StaffAccess.Roles);
        Permissions(UserPermissions.CanUpdateBodyMeasurement);
        Options(x => x.WithTags("BodyMeasurements"));
    }

    public override async Task HandleAsync(UpdateBodyMeasurementRequest request, CancellationToken cancellationToken)
    {
        var bodyMeasurementId = Route<Guid>("id", isRequired: true);

        var bodyMeasurement = await _context.BodyMeasurements
            .FirstOrDefaultAsync(x => x.Id == bodyMeasurementId, cancellationToken: cancellationToken);

        if (bodyMeasurement is null ||
            !await TrainingAccess.CanManageClient(_context, Resolve<ICurrentUserService>(), bodyMeasurement.ClientId, cancellationToken))
            ThrowError(ErrorCodes.NotFound);

        if (request.Height is > 0)
            bodyMeasurement.Height = request.Height.Value;
        bodyMeasurement.Weight = request.Weight;
        bodyMeasurement.Shoulders = request.Shoulders;
        bodyMeasurement.Chest = request.Chest;
        bodyMeasurement.UpperArm = request.UpperArm;
        bodyMeasurement.Waist = request.Waist;
        bodyMeasurement.Thigh = request.Thigh;
        bodyMeasurement.Calves = request.Calves;
        bodyMeasurement.Glutes = request.Glutes;

        _context.BodyMeasurements.Update(bodyMeasurement);

        var result = await _context.SaveChangesAsync(cancellationToken);

        if (result == 0)
            ThrowError(ErrorCodes.SavingError);

        await SendAsync(
            new StatusResponse(
                bodyMeasurement.Id, true
            ),
            cancellation: cancellationToken);
    }
}

public sealed class UpdateBodyMeasurementValidator : Validator<UpdateBodyMeasurementRequest>
{
    public UpdateBodyMeasurementValidator()
    {
        RuleFor(x => x.Height).GreaterThan(0).WithMessage(ErrorCodes.NotValid)
            .When(x => x.Height is not null);
        RuleFor(x => x.Weight).NotEmpty().WithMessage(ErrorCodes.Required);
        RuleFor(x => x.Shoulders).NotEmpty().WithMessage(ErrorCodes.Required);
        RuleFor(x => x.Chest).NotEmpty().WithMessage(ErrorCodes.Required);
        RuleFor(x => x.UpperArm).NotEmpty().WithMessage(ErrorCodes.Required);
        RuleFor(x => x.Waist).NotEmpty().WithMessage(ErrorCodes.Required);
        RuleFor(x => x.Thigh).NotEmpty().WithMessage(ErrorCodes.Required);
        RuleFor(x => x.Calves).NotEmpty().WithMessage(ErrorCodes.Required);
    }
}
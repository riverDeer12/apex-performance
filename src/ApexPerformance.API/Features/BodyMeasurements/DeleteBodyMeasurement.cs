using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Features.Clients;
using ApexPerformance.API.Features.Trainings;
using ApexPerformance.API.Services.Interfaces;
using ApexPerformance.API.Services;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.BodyMeasurements;

public record DeleteBodyMeasurementResponse(
    Guid Id
);

public class DeleteBodyMeasurementEndpoint : EndpointWithoutRequest<DeleteBodyMeasurementResponse>
{
    private readonly ApexPerformanceContext _context;

    public DeleteBodyMeasurementEndpoint(ApexPerformanceContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Delete("api/body-measurements/{id}");
        Roles(StaffAccess.Roles);
        Permissions(UserPermissions.CanDeleteBodyMeasurement);
        Options(x => x.WithTags("BodyMeasurements"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var bodyMeasurementId = Route<Guid>("id", isRequired: true);

        var bodyMeasurement =
            await _context.BodyMeasurements
                .FirstOrDefaultAsync(x => x.Id == bodyMeasurementId, cancellationToken: cancellationToken);

        if (bodyMeasurement is null ||
            !await TrainingAccess.CanManageClient(_context, Resolve<ICurrentUserService>(), bodyMeasurement.ClientId, cancellationToken))
            ThrowError(ErrorCodes.NotFound);

        bodyMeasurement.Delete();

        _context.BodyMeasurements.Update(bodyMeasurement);

        var result = await _context.SaveChangesAsync(cancellationToken);

        if (result == 0)
            ThrowError(ErrorCodes.SavingError);

        await SendAsync(
            new DeleteBodyMeasurementResponse(bodyMeasurement.Id),
            cancellation: cancellationToken);
    }
}
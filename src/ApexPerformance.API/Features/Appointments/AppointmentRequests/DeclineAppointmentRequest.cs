using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Utilities;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Appointments.AppointmentRequests;

public class DeclineAppointmentRequestEndpoint : EndpointWithoutRequest<DeclineAppointmentResponse>
{
    private readonly ApexPerformanceContext _context;

    public DeclineAppointmentRequestEndpoint(ApexPerformanceContext context)
    {
        _context = context;
    }
    
    public override void Configure()
    {
        // Changes data, so POST only (GET for old app versions was removed in December 2026).
        Verbs(Http.POST);
        Routes("api/appointment-requests/decline/{id}");
        Roles(UserRoles.SuperAdmin, UserRoles.Administrator, UserRoles.Coach);
        Options(x => x.WithTags("AppointmentRequests"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var appointmentRequestId = Route<Guid>("id", isRequired: true);

        // Under the lock of the request's appointment, like approving it (see AppointmentLock): the
        // status is read after the lock, so a request approved meanwhile is not declined.
        var appointmentId = await _context.AppointmentRequests
            .AsNoTracking()
            .Where(x => x.Id == appointmentRequestId)
            .Select(x => (Guid?)x.AppointmentId)
            .FirstOrDefaultAsync(cancellationToken);

        if (appointmentId is null)
            ThrowError(ErrorCodes.NotFound);

        await using var transaction =
            await AppointmentLock.BeginAsync(_context, appointmentId.Value, cancellationToken);

        var appointmentRequest = await _context.AppointmentRequests
            .Include(appointmentRequest => appointmentRequest.AppointmentRequestStatus)
            .FirstOrDefaultAsync(x => x.Id == appointmentRequestId,
                cancellationToken: cancellationToken);

        if (appointmentRequest is null)
            ThrowError(ErrorCodes.NotFound);
        
        var requestStatus = appointmentRequest.AppointmentRequestStatus;

        var declinedStatus =
            await _context.AppointmentRequestStatuses.FirstOrDefaultAsync(x =>
                x.Name == nameof(BusinessStatuses.Declined), cancellationToken: cancellationToken);

        if (declinedStatus is null)
            ThrowError(ErrorCodes.NotFound);
        
        if (requestStatus.Name == declinedStatus.Name)
            ThrowError(ErrorCodes.AlreadyChanged);

        // An approved request already canceled the appointment (or added the client): declining it
        // afterwards would only make its status wrong.
        if (requestStatus.Name == BusinessStatuses.Approved)
            ThrowError(ErrorCodes.AlreadyChanged);

        appointmentRequest.AppointmentRequestStatus = declinedStatus;

        _context.AppointmentRequests.Update(appointmentRequest);

        var result = await _context.SaveChangesAsync(cancellationToken);

        if (result == 0)
            ThrowError(ErrorCodes.SavingError);

        await transaction.CommitAsync(cancellationToken);

        await SendAsync(new DeclineAppointmentResponse(appointmentRequest.Id, true), 
            cancellation: cancellationToken);
    }
}
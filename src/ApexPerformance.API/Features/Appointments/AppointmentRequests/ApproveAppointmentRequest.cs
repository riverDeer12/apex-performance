using ApexPerformance.API.BackgroundJobs;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Services;
using ApexPerformance.API.Services.Interfaces;
using ApexPerformance.API.Utilities;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Appointments.AppointmentRequests;

public class ApproveAppointmentRequestEndpoint : EndpointWithoutRequest<ApproveAppointmentResponse>
{
    private readonly ApexPerformanceContext _context;
    private readonly IClientService _clientService;

    public ApproveAppointmentRequestEndpoint(ApexPerformanceContext context, IClientService clientService)
    {
        _context = context;
        _clientService = clientService;
    }

    public override void Configure()
    {
        // Changes data, so POST only (GET for old app versions was removed in December 2026).
        Verbs(Http.POST);
        Routes("api/appointment-requests/approve/{id}");
        Roles(UserRoles.SuperAdmin, UserRoles.Administrator, UserRoles.Coach);
        Options(x => x.WithTags("AppointmentRequests"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var appointmentRequestId = Route<Guid>("id", isRequired: true);

        // Approving a cancelation request cancels the appointment and gives the credits back: under
        // the appointment's lock, in one transaction (see AppointmentLock).
        var target = await _context.AppointmentRequests
            .AsNoTracking()
            .Where(x => x.Id == appointmentRequestId)
            .Select(x => new { x.AppointmentId, Type = x.AppointmentRequestType.Name })
            .FirstOrDefaultAsync(cancellationToken);

        if (target is null)
            ThrowError("appointmentRequest" + ErrorCodes.NotFound);

        if (target.Type == BusinessActions.CancelationRequest)
        {
            await ApproveCancelationRequest(appointmentRequestId, target.AppointmentId, cancellationToken);

            await SendAsync(new ApproveAppointmentResponse(appointmentRequestId, true),
                cancellation: cancellationToken);
            return;
        }

        // A join request: the request's status, the new client and their credit in one transaction,
        // under the appointment's lock and decided on what is read after it (see AppointmentLock).
        await using var transaction =
            await AppointmentLock.BeginAsync(_context, target.AppointmentId, cancellationToken);

        var appointmentRequest = await _context.AppointmentRequests
            .Include(appointmentRequest => appointmentRequest.AppointmentRequestStatus)
            .Include(appointmentRequest => appointmentRequest.AppointmentRequestType)
            .Include(appointmentRequest => appointmentRequest.Client)
            .FirstOrDefaultAsync(x => x.Id == appointmentRequestId,
                cancellationToken: cancellationToken);

        if (appointmentRequest is null)
            ThrowError(nameof(appointmentRequest) + ErrorCodes.NotFound);

        var requestStatus = appointmentRequest.AppointmentRequestStatus;

        var approvedStatus =
            await _context.AppointmentRequestStatuses.FirstOrDefaultAsync(x =>
                x.Name == nameof(BusinessStatuses.Approved), cancellationToken: cancellationToken);

        if (approvedStatus is null)
            ThrowError(ErrorCodes.NotFound);

        if (requestStatus.Name == approvedStatus.Name)
            ThrowError(ErrorCodes.AlreadyChanged);

        // A declined join request stays declined: approving it later would add the client anyway.
        if (requestStatus.Name == BusinessStatuses.Declined)
            ThrowError(ErrorCodes.AlreadyChanged);

        appointmentRequest.AppointmentRequestStatus = approvedStatus;

        _context.AppointmentRequests.Update(appointmentRequest);

        var result = await _context.SaveChangesAsync(cancellationToken);

        if (result == 0)
            ThrowError(ErrorCodes.SavingError);

        var appointment = await _context.Appointments
            .Include(appointment => appointment.Clients)
            .ThenInclude(clientAppointment => clientAppointment.Client)
            .Include(appointment => appointment.AppointmentStatus)
            .FirstOrDefaultAsync(x => x.Id == appointmentRequest.AppointmentId,
                cancellationToken: cancellationToken);

        if (appointment is null)
            ThrowError(ErrorCodes.NotFound);

        var lowCreditClients = new List<Client>();

        switch (appointmentRequest.AppointmentRequestType.Name)
        {
            case BusinessActions.JoinRequest:
                lowCreditClients =
                    await JoinClientToAppointment(appointment, appointmentRequest.Client, cancellationToken);
                break;
        }

        await transaction.CommitAsync(cancellationToken);

        // Notices only once the change is committed.
        _clientService.NotifyLowCredits(lowCreditClients);

        // Usually already scheduled; the reminder goes to all clients the appointment has then.
        AppointmentReminderJob.Schedule(appointment.Id, appointment.AppointmentStatus.Name, appointment.StartTime,
            Logger);

        await SendAsync(new ApproveAppointmentResponse(appointmentRequest.Id, true),
            cancellation: cancellationToken);
    }

    private async Task<List<Client>> JoinClientToAppointment(Appointment appointment, Client client,
        CancellationToken cancellationToken)
    {
        var clientAppointment = new ClientAppointment
        {
            ClientId = client.Id,
            Client = client,
            AppointmentId = appointment.Id,
            Appointment = appointment
        };

        appointment.Clients.Add(clientAppointment);
        
        _context.Appointments.Update(appointment);

        var result = await _context.SaveChangesAsync(cancellationToken);

        if (result == 0)
            ThrowError(ErrorCodes.SavingError);
        
        var clients = new List<Client>{client};

        return await _clientService.RemoveClientsCredits(clients, 1, cancellationToken);
    }

    /// <summary>
    /// The request's status, the appointment's status and the credits in one transaction, decided
    /// on what is read after the lock: a second approval of the same request finds it approved and
    /// changes nothing; another cancelation of the appointment finds it canceled and gives no
    /// credits back again.
    /// </summary>
    private async Task ApproveCancelationRequest(Guid appointmentRequestId, Guid appointmentId,
        CancellationToken cancellationToken)
    {
        await using var transaction = await AppointmentLock.BeginAsync(_context, appointmentId, cancellationToken);

        var appointmentRequest = await _context.AppointmentRequests
            .Include(appointmentRequest => appointmentRequest.AppointmentRequestStatus)
            .FirstOrDefaultAsync(x => x.Id == appointmentRequestId, cancellationToken: cancellationToken);

        if (appointmentRequest is null)
            ThrowError(nameof(appointmentRequest) + ErrorCodes.NotFound);

        var approvedStatus =
            await _context.AppointmentRequestStatuses.FirstOrDefaultAsync(x =>
                x.Name == nameof(BusinessStatuses.Approved), cancellationToken: cancellationToken);

        if (approvedStatus is null)
            ThrowError(ErrorCodes.NotFound);

        if (appointmentRequest.AppointmentRequestStatus.Name == approvedStatus.Name)
            ThrowError(ErrorCodes.AlreadyChanged);

        appointmentRequest.AppointmentRequestStatus = approvedStatus;

        _context.AppointmentRequests.Update(appointmentRequest);

        var requestResult = await _context.SaveChangesAsync(cancellationToken);

        if (requestResult == 0)
            ThrowError(ErrorCodes.SavingError);

        var appointment = await _context.Appointments
            .Include(appointment => appointment.Clients)
            .ThenInclude(clientAppointment => clientAppointment.Client)
            .Include(appointment => appointment.AppointmentStatus)
            .FirstOrDefaultAsync(x => x.Id == appointmentId, cancellationToken: cancellationToken);

        if (appointment is null)
            ThrowError(ErrorCodes.NotFound);

        var clients = appointment.Clients.Select(x => x.Client).ToList();

        await ChangeAppointmentStatusToCanceled(appointment, clients, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    private async Task ChangeAppointmentStatusToCanceled(Appointment appointment, List<Client> clients,
        CancellationToken cancellationToken)
    {
        var previousStatus = appointment.AppointmentStatus.Name;

        // Already canceled (by the coach, or another request) or declined: the request is
        // answered, nothing changes and no credits are given back again.
        if (AppointmentStatusChanges.CancelError(previousStatus) is not null)
            return;

        var updatedStatus = await _context.AppointmentStatuses.SingleAsync(
            x => x.Name == BusinessStatuses.Canceled, cancellationToken: cancellationToken);

        appointment.AppointmentStatus = updatedStatus;

        _context.Appointments.Update(appointment);

        var result = await _context.SaveChangesAsync(cancellationToken);

        if (result == 0)
            ThrowError(ErrorCodes.SavingError);

        // Only credits that were taken (approved or started); a pending appointment had none.
        if (AppointmentStatusChanges.RefundsCredits(previousStatus))
            await _clientService.AddClientsCredits(clients, 1, cancellationToken);
    }
}
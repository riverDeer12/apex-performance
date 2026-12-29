using ApexPerformance.API.BackgroundJobs;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Services;
using ApexPerformance.API.Services.Interfaces;
using ApexPerformance.API.Shared.DataTransferObjects;
using ApexPerformance.API.Utilities;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Appointments;

public class JoinAppointmentEndpoint : EndpointWithoutRequest<StatusResponse>
{
    private readonly ApexPerformanceContext _context;
    private readonly IEmailService _emailService;
    private readonly IClientService _clientService;

    public JoinAppointmentEndpoint(IEmailService emailService,
        ApexPerformanceContext context, IClientService clientService)
    {
        _emailService = emailService;
        _context = context;
        _clientService = clientService;
    }

    public override void Configure()
    {
        Post("api/appointments/join/{id}");
        // Approves a client's join request, so only the staff may call it: a client sending
        // the id of their own request would otherwise join without the coach.
        Roles(UserRoles.SuperAdmin, UserRoles.Administrator, UserRoles.Coach);
        Options(x => x.WithTags("Appointments"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var appointmentRequestId = Route<Guid>("id", isRequired: true);

        // The request's status, the new client and their credit in one transaction, under the lock of
        // the request's appointment and decided on what is read after it (see AppointmentLock): approving
        // the same request twice at once (or here and through appointment-requests/approve) added the
        // client twice and took two credits.
        var appointmentId = await _context.AppointmentRequests
            .AsNoTracking()
            .Where(x => x.Id == appointmentRequestId)
            .Select(x => (Guid?)x.AppointmentId)
            .FirstOrDefaultAsync(cancellationToken);

        if (appointmentId is null)
            ThrowError("Appointment Request is not found.");

        await using var transaction =
            await AppointmentLock.BeginAsync(_context, appointmentId.Value, cancellationToken);

        var appointmentRequest =
            await _context.AppointmentRequests
                .Include(appointmentRequest => appointmentRequest.Client)
                .Include(appointmentRequest => appointmentRequest.AppointmentRequestType)
                .Include(appointmentRequest => appointmentRequest.AppointmentRequestStatus)
                .FirstOrDefaultAsync(x => x.Id == appointmentRequestId, cancellationToken: cancellationToken);

        if (appointmentRequest is null)
            ThrowError("Appointment Request is not found.");

        // Only a join request still waiting for an answer: not one approved or declined before,
        // and not a cancelation request.
        if (appointmentRequest.AppointmentRequestType.Name != BusinessActions.JoinRequest)
            ThrowError(ErrorCodes.NotValid);

        if (appointmentRequest.AppointmentRequestStatus.Name != BusinessStatuses.Pending)
            ThrowError(ErrorCodes.AlreadyChanged);

        var approvedStatus =
            await _context.AppointmentRequestStatuses.FirstOrDefaultAsync(x => x.Name == BusinessStatuses.Approved,
                cancellationToken: cancellationToken);

        if (approvedStatus is null)
            ThrowError("Approved Status is not found.");

        var appointment =
            await _context.Appointments
                .Include(appointment => appointment.Clients)
                .ThenInclude(clientAppointment => clientAppointment.Client)
                .Include(appointment => appointment.TimeSlot)
                .Include(appointment => appointment.AppointmentStatus)
                .FirstOrDefaultAsync(x => x.Id == appointmentRequest.AppointmentId,
                    cancellationToken: cancellationToken);

        if (appointment is null)
            ThrowError("Appointment Request is not found.");

        appointmentRequest.AppointmentRequestStatus = approvedStatus;
        
        var appointmentExistingClients = appointment.Clients.Select(x => x.Client).ToList();

        var joiningClient = new ClientAppointment
        {
            ClientId = appointmentRequest.Client.Id,
            Client = appointmentRequest.Client,
            AppointmentId = appointment.Id,
            Appointment = appointment
        };

        appointment.Clients.Add(joiningClient);

        _context.Appointments.Update(appointment);

        _context.AppointmentRequests.Update(appointmentRequest);

        var result = await _context.SaveChangesAsync(cancellationToken: cancellationToken);

        if (result == 0)
            ThrowError(ErrorCodes.SavingError);

        var lowCreditClients =
            await _clientService.RemoveClientsCredits([appointmentRequest.Client], 1, cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        // Notices only once the change is committed.
        _clientService.NotifyLowCredits(lowCreditClients);

        // Usually already scheduled; the reminder goes to all clients the appointment has then.
        AppointmentReminderJob.Schedule(appointment.Id, appointment.AppointmentStatus.Name, appointment.StartTime,
            Logger);
        
        _emailService.SendJoinedAppointmentEmail(appointment, appointmentExistingClients,
            appointmentRequest.Client);

        await SendAsync(new StatusResponse(appointment.Id, true), cancellation: cancellationToken);
    }
}
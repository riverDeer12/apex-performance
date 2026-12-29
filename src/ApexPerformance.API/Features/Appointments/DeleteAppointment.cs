using ApexPerformance.API.BackgroundJobs;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Features.Clients;
using ApexPerformance.API.Services;
using ApexPerformance.API.Services.Interfaces;
using ApexPerformance.API.Utilities;
using FastEndpoints;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Appointments;

public record DeleteAppointmentResponse(
    Guid Id
);

/// <summary>
/// Soft-deletes the appointment. Like cancelling it: the clients get back the credits that were taken
/// (approved or started, see <see cref="AppointmentStatusChanges"/>) and are told it is off. Before,
/// deleting a charged appointment kept the clients' credits and told no one.
/// </summary>
public class DeleteAppointmentEndpoint : EndpointWithoutRequest<DeleteAppointmentResponse>
{
    private readonly ApexPerformanceContext _context;
    private readonly IClientService _clientService;
    private readonly IBackgroundJobClient _jobs;

    public DeleteAppointmentEndpoint(ApexPerformanceContext context, IClientService clientService,
        IBackgroundJobClient jobs)
    {
        _context = context;
        _clientService = clientService;
        _jobs = jobs;
    }

    public override void Configure()
    {
        Delete("api/appointments/{id}");
        Roles(StaffAccess.Roles);
        Permissions(UserPermissions.CanDeleteAppointment);
        Options(x => x.WithTags("Appointments"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var appointmentId = Route<Guid>("id", isRequired: true);

        // Deletion and credits in one transaction, under the appointment's lock: a cancel or delete
        // at the same time sees the appointment gone (not found) and gives nothing back again.
        await using var transaction = await AppointmentLock.BeginAsync(_context, appointmentId, cancellationToken);

        var appointment =
            await _context.Appointments
                .Include(appointment => appointment.AppointmentStatus)
                .FirstOrDefaultAsync(x => x.Id == appointmentId, cancellationToken: cancellationToken);

        if (appointment is null ||
            !await AppointmentAccess.CanManage(_context, Resolve<ICurrentUserService>(), appointment.Id,
                cancellationToken))
            ThrowError(ErrorCodes.NotFound);

        var previousStatus = appointment.AppointmentStatus.Name;

        var clients = await _clientService.GetClientsByAppointmentId(appointmentId, cancellationToken);

        appointment.Delete();

        _context.Appointments.Update(appointment);

        var result = await _context.SaveChangesAsync(cancellationToken);

        if (result == 0)
            ThrowError(ErrorCodes.SavingError);

        // Only credits that were taken (approved or started) are given back.
        if (AppointmentStatusChanges.RefundsCredits(previousStatus))
            await _clientService.AddClientsCredits(clients, 1, cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        // Notifications only once the change is committed.
        var clientIds = clients.Select(x => x.Id).ToList();

        if (clientIds.Count > 0)
            _jobs.Enqueue<AppointmentDeletedJob>(job => job.Run(clientIds, appointmentId));

        await SendAsync(
            new DeleteAppointmentResponse(appointment.Id),
            cancellation: cancellationToken);
    }
}

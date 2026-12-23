using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Appointments.RecurringAppointments;

/// <param name="Skipped">Null when the appointment will be made, otherwise "NoCredits" or "SlotTaken".</param>
/// <param name="ClientsWithoutCredits">Clients skipped for lack of credits (the others still get it).</param>
public record PlannedAppointmentResponse(
    DateTimeOffset StartTime,
    DateTimeOffset EndTime,
    string Type,
    List<string> Clients,
    List<string> ClientsWithoutCredits,
    string? Skipped);

/// <param name="Credits">Credits that generating takes, one per client of every appointment made.</param>
public record NextWeekPreviewResponse(List<PlannedAppointmentResponse> Appointments, int AppointmentsToMake, int Credits);

/// <summary>
/// What "Generate next week's schedule" (POST api/recurring-appointments/generate-next-week) would make,
/// without changing anything or sending anything: the coach checks it before generating.
/// </summary>
public class PreviewNextWeekAppointmentsEndpoint : EndpointWithoutRequest<NextWeekPreviewResponse>
{
    private readonly ApexPerformanceContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly IAppointmentService _appointmentService;

    public PreviewNextWeekAppointmentsEndpoint(ApexPerformanceContext context, ICurrentUserService currentUserService,
        IAppointmentService appointmentService)
    {
        _context = context;
        _currentUserService = currentUserService;
        _appointmentService = appointmentService;
    }

    public override void Configure()
    {
        Get("api/recurring-appointments/next-week/preview");
        Roles(UserRoles.Coach);
        Options(x => x.WithTags("RecurringAppointments"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var coach = await _context.Coaches.AsNoTracking()
            .FirstOrDefaultAsync(x => x.UserId == _currentUserService.UserId, cancellationToken);

        if (coach is null)
            ThrowError(ErrorCodes.NotFound);

        var plan = await NextWeekPlan.BuildAsync(
            await NextWeekPlan.RecurringAppointmentsOf(_context, coach.Id, cancellationToken),
            (start, recurring) => _appointmentService.CheckFreeSlot(start, recurring.TimeSlot, cancellationToken));

        await SendAsync(new NextWeekPreviewResponse(
            plan.Select(x => new PlannedAppointmentResponse(x.StartTime, x.EndTime, x.Recurring.AppointmentType.Name,
                    x.Clients.Select(c => c.FullName).ToList(),
                    x.WithoutCredits.Select(c => c.FullName).ToList(),
                    x.Skipped))
                .ToList(),
            plan.Count(x => x.Skipped is null),
            plan.Sum(x => x.Clients.Count)), cancellation: cancellationToken);
    }
}

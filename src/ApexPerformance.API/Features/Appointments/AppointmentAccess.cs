using ApexPerformance.API.Database;
using ApexPerformance.API.Features.Trainings;
using ApexPerformance.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Appointments;

/// <summary>
/// Administrators change any appointment; a coach only one they lead or that has one of
/// their clients (a coach standing in for another). Clients don't change the status at all:
/// they send cancelation and join requests (see Features/Clients/StaffAccess).
/// </summary>
public static class AppointmentAccess
{
    public static async Task<bool> CanManage(ApexPerformanceContext context,
        ICurrentUserService currentUserService, Guid appointmentId, CancellationToken cancellationToken)
    {
        if (TrainingAccess.IsAdministrator(currentUserService))
            return true;

        if (!currentUserService.LoggedUserHasRole(Constants.UserRoles.Coach))
            return false;

        var userId = currentUserService.UserId;

        return await context.Appointments
            .Where(x => x.Id == appointmentId)
            .AnyAsync(x =>
                    x.Coaches.Any(c => c.Coach.UserId == userId) ||
                    x.Clients.Any(c => context.CoachClients.Any(cc =>
                        cc.ClientId == c.ClientId && cc.Coach.UserId == userId)),
                cancellationToken);
    }
}

using ApexPerformance.API.Constants;

namespace ApexPerformance.API.Features.Clients;

/// <summary>
/// Roles that change clients' data (the client record, appointments' status, body
/// measurements, FMS). The permissions on these endpoints come from the database and
/// were also given to the client role; the roles here keep clients out whatever the
/// permissions are, and in the handlers a coach may change only their own clients
/// (<see cref="Trainings.TrainingAccess.CanManageClient"/>).
/// </summary>
public static class StaffAccess
{
    public static readonly string[] Roles = [UserRoles.SuperAdmin, UserRoles.Administrator, UserRoles.Coach];
}

using ApexPerformance.API.Constants;

namespace ApexPerformance.API.Utilities;

/// <summary>
/// What a client may do with POST api/appointments. A client books only for
/// themself, and only a free slot from tomorrow on: the new appointment then
/// waits for the coach (Pending). Joining an appointment that already exists
/// goes through a join request (POST api/appointment-requests/join/{id}),
/// which the coach approves; the apps already do so. Before, the endpoint
/// added the client to the existing appointment at once and charged the
/// credit, without the coach, and for any clients the request named.
/// The staff may book for any clients and add them to existing appointments.
/// </summary>
public static class ClientBooking
{
    /// <summary>
    /// Error code for a client's booking, or null when it is allowed.
    /// </summary>
    /// <param name="requestClientIds">Clients the request names.</param>
    /// <param name="ownClientId">The logged-in client's id, null if the user has no client.</param>
    /// <param name="slotAvailable">Whether a new appointment can be made (free slot, not today).</param>
    public static string? Error(IReadOnlyCollection<Guid> requestClientIds, Guid? ownClientId, bool slotAvailable)
    {
        if (ownClientId is null || requestClientIds.Count != 1 || !requestClientIds.Contains(ownClientId.Value))
            return ErrorCodes.UnauthorizedAction;

        return slotAvailable ? null : ErrorCodes.NotValid;
    }
}

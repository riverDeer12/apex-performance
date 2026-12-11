using ApexPerformance.API.Constants;

namespace ApexPerformance.API.Utilities;

/// <summary>
/// Which status changes the staff may make on an appointment, and what they do to credits.
/// The clients' credits are taken when an appointment is approved and given back when an
/// approved (or started) one is canceled or declined. Before, approve took a credit and cancel
/// gave one back on every call, whatever the status was: cancelling the same appointment again
/// gave the clients a credit each time, approving it again took one each time, and a pending
/// appointment (never charged) gave a credit back when canceled.
/// </summary>
public static class AppointmentStatusChanges
{
    /// <summary>Statuses in which the clients' credits have been taken.</summary>
    public static bool IsCharged(string status)
        => status is BusinessStatuses.Approved or BusinessStatuses.InProgress;

    /// <summary>Error code for approving, or null. Declined ones may be approved later.</summary>
    public static string? ApproveError(string current)
        => current is BusinessStatuses.Pending or BusinessStatuses.Declined ? null : ErrorCodes.AlreadyChanged;

    public static string? DeclineError(string current)
        => current is BusinessStatuses.Pending or BusinessStatuses.Approved ? null : ErrorCodes.AlreadyChanged;

    public static string? CancelError(string current)
        => current is BusinessStatuses.Pending or BusinessStatuses.Approved or BusinessStatuses.InProgress
            ? null
            : ErrorCodes.AlreadyChanged;

    /// <summary>Only an approved appointment (credits taken) is started.</summary>
    public static string? ProgressError(string current)
        => current is BusinessStatuses.Approved ? null : ErrorCodes.AlreadyChanged;

    /// <summary>Whether leaving <paramref name="current"/> for canceled or declined gives the credits back.</summary>
    public static bool RefundsCredits(string current) => IsCharged(current);
}

using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using Microsoft.EntityFrameworkCore;
using ApexPerformance.API.Shared.Extensions;

namespace ApexPerformance.API.Features.Appointments.RecurringAppointments;

/// <summary>
/// What "Generate next week's schedule" makes from a coach's recurring appointments, the same for the
/// preview (GET .../next-week/preview) and the generation itself, so the coach sees exactly what happens.
/// Only active recurring appointments that aren't deleted (before 23.12.2026 inactive ones were generated
/// too). In order of their date and time: a client with one credit in two of them gets the first.
/// </summary>
public static class NextWeekPlan
{
    public const string NoCredits = "NoCredits";
    public const string SlotTaken = "SlotTaken";

    /// <param name="Clients">Clients who get the appointment (each gives one credit).</param>
    /// <param name="WithoutCredits">Clients of the recurring appointment skipped for lack of credits.</param>
    /// <param name="Skipped">Null when the appointment is made, otherwise why not (NoCredits, SlotTaken).</param>
    public record Item(
        RecurringAppointment Recurring,
        DateTimeOffset StartTime,
        DateTimeOffset EndTime,
        List<Client> Clients,
        List<Client> WithoutCredits,
        string? Skipped);

    /// <summary>The coach's recurring appointments with what the plan needs.</summary>
    public static Task<List<RecurringAppointment>> RecurringAppointmentsOf(ApexPerformanceContext context, Guid coachId,
        CancellationToken cancellationToken)
        => context.RecurringAppointments
            .Where(x => x.CoachId == coachId)
            .Include(x => x.TimeSlot)
            .Include(x => x.AppointmentType)
            .Include(x => x.Clients)
            .ThenInclude(x => x.Client)
            .Include(x => x.Coach)
            .ToListAsync(cancellationToken);

    public static async Task<List<Item>> BuildAsync(IEnumerable<RecurringAppointment> recurringAppointments,
        Func<DateTimeOffset, RecurringAppointment, Task<bool>> isSlotFree)
    {
        var active = recurringAppointments
            .Where(x => x.IsActive && !x.IsDeleted)
            .Select(x =>
            {
                var date = DateExtensions.GetNextWeekday(x.TimeSlot.Day);
                return (Recurring: x,
                    Start: DateExtensions.CombineDateAndTime(date, x.TimeSlot.StartTime),
                    End: DateExtensions.CombineDateAndTime(date, x.TimeSlot.EndTime));
            })
            .OrderBy(x => x.Start)
            .ToList();

        var creditsLeft = active
            .SelectMany(x => x.Recurring.Clients.Select(y => y.Client))
            .GroupBy(x => x.Id)
            .ToDictionary(x => x.Key, x => x.First().Credits);

        var items = new List<Item>();

        foreach (var (recurring, start, end) in active)
        {
            var (withCredits, withoutCredits) =
                RecurringCredits.Split(recurring.Clients.Select(x => x.Client).ToList(), creditsLeft);

            string? skipped = null;
            if (withCredits.Count is 0)
                skipped = NoCredits;
            else if (!await isSlotFree(start, recurring))
                skipped = SlotTaken;

            if (skipped is null)
                foreach (var client in withCredits)
                    creditsLeft[client.Id]--;

            items.Add(new Item(recurring, start, end, skipped is null ? withCredits : [], withoutCredits, skipped));
        }

        return items;
    }
}

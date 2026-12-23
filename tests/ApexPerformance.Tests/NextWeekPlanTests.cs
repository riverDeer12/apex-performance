using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Database.Entities.Catalog;
using ApexPerformance.API.Features.Appointments.RecurringAppointments;

namespace ApexPerformance.Tests;

/// <summary>
/// The plan behind the preview and the generation of next week's schedule: only active recurring
/// appointments, a client without credits skipped alone, credits counted over the week in date order.
/// </summary>
public class NextWeekPlanTests
{
    private static readonly Coach Coach = new() { FirstName = "C", LastName = "D", Email = "", Phone = "" };
    private static readonly AppointmentType Type = new() { Name = "Individualni", Description = "" };

    private static Client NewClient(string name, int credits)
        => new() { Id = Guid.NewGuid(), FirstName = name, LastName = "X", Email = "", Phone = "", Credits = credits };

    private static RecurringAppointment Recurring(DayOfWeek day, int hour, params Client[] clients)
    {
        var recurring = new RecurringAppointment
        {
            Id = Guid.NewGuid(), Coach = Coach, AppointmentType = Type, IsActive = true,
            TimeSlot = new TimeSlot { Id = Guid.NewGuid(), Day = day, StartTime = new TimeOnly(hour, 0), EndTime = new TimeOnly(hour + 1, 15) }
        };
        recurring.Clients = clients.Select(x => new ClientRecurringAppointment { Client = x, ClientId = x.Id, RecurringAppointment = recurring }).ToList();
        return recurring;
    }

    private static Task<bool> Free(DateTimeOffset start, RecurringAppointment recurring) => Task.FromResult(true);

    [Fact]
    public async Task Inactive_and_deleted_recurring_appointments_make_nothing()
    {
        var inactive = Recurring(DayOfWeek.Tuesday, 17, NewClient("Ana", 5));
        inactive.IsActive = false;
        var deleted = Recurring(DayOfWeek.Wednesday, 17, NewClient("Marko", 5));
        deleted.Delete();

        Assert.Empty(await NextWeekPlan.BuildAsync([inactive, deleted], Free));
    }

    [Fact]
    public async Task A_client_without_credits_is_skipped_alone()
    {
        var ana = NewClient("Ana", 3);
        var petra = NewClient("Petra", 0);

        var item = Assert.Single(await NextWeekPlan.BuildAsync([Recurring(DayOfWeek.Tuesday, 17, ana, petra)], Free));

        Assert.Null(item.Skipped);
        Assert.Equal([ana], item.Clients);
        Assert.Equal([petra], item.WithoutCredits);
    }

    [Fact]
    public async Task One_credit_goes_to_the_earlier_appointment_of_the_week()
    {
        var ana = NewClient("Ana", 1);
        var friday = Recurring(DayOfWeek.Friday, 9, ana);
        var monday = Recurring(DayOfWeek.Monday, 9, ana);

        var plan = await NextWeekPlan.BuildAsync([friday, monday], Free);

        // The order is by date, whichever day comes first from today.
        Assert.Null(plan[0].Skipped);
        Assert.Equal(NextWeekPlan.NoCredits, plan[1].Skipped);
        Assert.True(plan[0].StartTime < plan[1].StartTime);
    }

    [Fact]
    public async Task A_taken_slot_is_skipped_and_keeps_the_credits()
    {
        var ana = NewClient("Ana", 1);
        var taken = Recurring(DayOfWeek.Tuesday, 9, ana);
        var free = Recurring(DayOfWeek.Tuesday, 18, ana);

        var plan = await NextWeekPlan.BuildAsync([taken, free],
            (_, recurring) => Task.FromResult(recurring != taken));

        Assert.Equal(NextWeekPlan.SlotTaken, plan[0].Skipped);
        Assert.Empty(plan[0].Clients);
        Assert.Null(plan[1].Skipped);
        Assert.Equal([ana], plan[1].Clients);
    }
}

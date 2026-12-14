using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Database.Entities.Catalog;
using ApexPerformance.API.Features.TimeSlots;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApexPerformance.Tests;

/// <summary>
/// The administrators' list of time slots (GET api/time-slots/all) says whether a slot is active:
/// activity is set per coach, so a slot is active while at least one coach offers it.
/// </summary>
public class AdminTimeSlotsTests
{
    public AdminTimeSlotsTests() => Factory.RegisterTestServices(s => s.AddHttpContextAccessor());

    private sealed class NoUser : ICurrentUserService
    {
        public Guid UserId => Guid.Empty;
        public bool LoggedUserHasRole(string requiredRole) => false;
    }

    [Fact]
    public async Task A_slot_is_active_while_at_least_one_coach_offers_it()
    {
        var context = new ApexPerformanceContext(
            new DbContextOptionsBuilder<ApexPerformanceContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options, new NoUser());

        Coach NewCoach(string firstName) => new()
        {
            Id = Guid.NewGuid(), UserId = Guid.NewGuid(), FirstName = firstName, LastName = "Kovač",
            Email = firstName.ToLower() + "@example.com", Phone = ""
        };

        var marko = NewCoach("Marko");
        var ivan = NewCoach("Ivan");

        TimeSlot NewSlot(DayOfWeek day, int hour) => new()
        {
            Id = Guid.NewGuid(), Day = day, StartTime = new TimeOnly(hour, 15), EndTime = new TimeOnly(hour + 1, 15)
        };

        var offered = NewSlot(DayOfWeek.Monday, 6);
        var switchedOff = NewSlot(DayOfWeek.Tuesday, 7);
        var unused = NewSlot(DayOfWeek.Wednesday, 8);

        context.AddRange(marko, ivan, offered, switchedOff, unused);
        context.AddRange(
            new CoachTimeSlot { CoachId = marko.Id, TimeSlotId = offered.Id, IsActive = false },
            new CoachTimeSlot { CoachId = ivan.Id, TimeSlotId = offered.Id, IsActive = true },
            new CoachTimeSlot { CoachId = marko.Id, TimeSlotId = switchedOff.Id, IsActive = false });
        await context.SaveChangesAsync();

        var endpoint = Factory.Create<GetAllTimeSlotsEndpoint>(new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddHttpContextAccessor().AddLogging().BuildServiceProvider()
        }, context);
        await endpoint.HandleAsync(CancellationToken.None);

        var status = endpoint.Response.ToDictionary(x => x.Id, x => x.Status);
        Assert.True(status[offered.Id]);
        Assert.False(status[switchedOff.Id]);
        Assert.False(status[unused.Id]);
        Assert.Equal("Monday", endpoint.Response.Single(x => x.Id == offered.Id).Day);
    }
}

using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.TimeSlots;

/// <summary>
/// A time slot in the administrators' list. Activity is set per coach, so Status is true while
/// at least one coach offers the slot (CoachTimeSlot.IsActive) and false otherwise.
/// </summary>
public record GetAllTimeSlotsResponse(
    Guid Id,
    string Name,
    string Day,
    TimeOnly StartTime,
    TimeOnly EndTime,
    bool Status);

public class GetAllTimeSlotsEndpoint : EndpointWithoutRequest<List<GetAllTimeSlotsResponse>>
{
    private readonly ApexPerformanceContext _context;

    public GetAllTimeSlotsEndpoint(ApexPerformanceContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Get("api/time-slots/all");
        Roles(UserRoles.SuperAdmin, UserRoles.Administrator);
        Options(x => x.WithTags("TimeSlots"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var timeSlots = (await _context.TimeSlots
            .Include(x => x.Coaches)
            .OrderBy(x => x.StartTime)
            .ThenBy(x => x.Day)
            .ToListAsync(cancellationToken));

        if (timeSlots.Count == 0)
        {
            await SendAsync([], cancellation: cancellationToken);
            return;
        }

        await SendAsync(timeSlots.Select(x
                => new GetAllTimeSlotsResponse(x.Id, $"{x.StartTime} - {x.EndTime}",
                    Enum.GetName(typeof(DayOfWeek), x.Day)!,
                    x.StartTime, x.EndTime, x.Coaches.Any(c => c.IsActive)))
            .ToList(), cancellation: cancellationToken);
    }
}
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Features.Clients;
using ApexPerformance.API.Services;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Appointments.RecurringAppointments;

public record CreateRecurringAppointmentRequest(List<Guid> Clients, Guid Coach, Guid TimeSlot, Guid Type);

public record CreateRecurringAppointmentResponse(Guid Id);

public class
    CreateRecurringAppointmentEndpoint : Endpoint<CreateRecurringAppointmentRequest, CreateRecurringAppointmentResponse>
{
    private readonly ApexPerformanceContext _context;
    private readonly IRecurringAppointmentService _recurringAppointmentService;

    public CreateRecurringAppointmentEndpoint(ApexPerformanceContext context,
        IRecurringAppointmentService recurringAppointmentService)
    {
        _context = context;
        _recurringAppointmentService = recurringAppointmentService;
    }

    public override void Configure()
    {
        Post("api/recurring-appointments");
        Permissions(UserPermissions.CanCreateRecurringAppointment);
        Options(x => x.WithTags("RecurringAppointments"));
    }

    public override async Task HandleAsync(CreateRecurringAppointmentRequest request,
        CancellationToken cancellationToken)
    {
        // A demo client goes only with a demo coach (DemoAccounts).
        if (!await DemoAccounts.SameSide(_context, [request.Coach], request.Clients, cancellationToken))
            ThrowError(ErrorCodes.NotValid);

        var coach =
            await _context.Coaches.SingleAsync(x => x.Id == request.Coach,
                cancellationToken: cancellationToken);

        var timeSlot =
            await _context.TimeSlots.SingleAsync(x => x.Id == request.TimeSlot,
                cancellationToken: cancellationToken);

        var type =
            await _context.AppointmentTypes.SingleAsync(x => x.Id == request.Type,
                cancellationToken: cancellationToken);

        var clients = _context.Clients
            .Where(x => request.Clients.Contains(x.Id))
            .ToList();

        if (!_recurringAppointmentService.CheckIfRecurringAvailable(request.Coach, request.TimeSlot))
            ThrowError(ErrorCodes.NotValid);

        var newRecurringAppointment = new RecurringAppointment
        {
            Coach = coach,
            TimeSlot = timeSlot,
            AppointmentType = type,
            IsActive = true
        };

        _context.RecurringAppointments.Add(newRecurringAppointment);

        var result = await _context.SaveChangesAsync(cancellationToken);

        if (result == 0)
            ThrowError(ErrorCodes.SavingError);

        await _recurringAppointmentService.UpdateClients(clients, newRecurringAppointment, cancellationToken);

        await SendAsync(new CreateRecurringAppointmentResponse(newRecurringAppointment.Id),
            cancellation: cancellationToken);
    }
}

public sealed class CreateRecurringAppointmentValidator
    : Validator<CreateRecurringAppointmentRequest>
{
    public CreateRecurringAppointmentValidator()
    {
        RuleFor(x => x.Clients)
            .NotEmpty().WithMessage(ErrorCodes.Required)
            .Must(list => list.Distinct().Count() == list.Count)
            .WithMessage(ErrorCodes.DuplicatesNotAllowed)
            .MustAsync(async (clientIds, cancellationToken) =>
            {
                var db = Resolve<ApexPerformanceContext>();
                var numberOfClients = await db.Clients
                    .Where(client => clientIds.Contains(client.Id))
                    .CountAsync(cancellationToken);

                return numberOfClients == clientIds.Count;
            })
            .WithMessage(ErrorCodes.NotFound);

        RuleFor(x => x.Coach)
            .NotEmpty().WithMessage(ErrorCodes.Required)
            .MustAsync((id, cancellationToken)
                =>
            {
                var db = Resolve<ApexPerformanceContext>();
                return db.Coaches.AnyAsync(coach => coach.Id == id, cancellationToken);
            })
            .WithMessage(ErrorCodes.NotFound);

        RuleFor(x => x.TimeSlot)
            .NotEmpty().WithMessage(ErrorCodes.Required)
            .MustAsync((id, cancellationToken)
                =>
            {
                var db = Resolve<ApexPerformanceContext>();
                return db.TimeSlots.AnyAsync(timeSlot => timeSlot.Id == id, cancellationToken);
            })
            .WithMessage(ErrorCodes.NotFound);

        RuleFor(x => x.Type)
            .NotEmpty().WithMessage(ErrorCodes.Required)
            .MustAsync((id, cancellationToken)
                =>
            {
                var db = Resolve<ApexPerformanceContext>();
                return db.AppointmentTypes.AnyAsync(appointmentType => appointmentType.Id == id,
                    cancellationToken);
            })
            .WithMessage(ErrorCodes.NotFound);
    }
}
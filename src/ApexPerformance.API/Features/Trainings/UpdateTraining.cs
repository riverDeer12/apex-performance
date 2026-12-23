using ApexPerformance.API.BackgroundJobs;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Trainings;

public record UpdateTrainingRequest(
    Guid Client,
    string Name,
    DateTimeOffset Date,
    string? Note,
    bool IsCompleted,
    List<TrainingExerciseRequest>? Exercises,
    // Push notification to the client, only sent when true.
    bool? NotifyClient = null,
    // Optional: the session of clients training at the same time. Null keeps
    // the training's session (older apps), an empty id takes it out of it.
    Guid? SessionId = null
);

public class UpdateTrainingEndpoint : Endpoint<UpdateTrainingRequest, TrainingResponse>
{
    private readonly ApexPerformanceContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly IPersonalRecordService _personalRecordService;

    public UpdateTrainingEndpoint(ApexPerformanceContext context, ICurrentUserService currentUserService,
        IPersonalRecordService personalRecordService)
    {
        _context = context;
        _currentUserService = currentUserService;
        _personalRecordService = personalRecordService;
    }

    public override void Configure()
    {
        Put("api/trainings/{id}");
        // Clients can only view their trainings.
        Roles(UserRoles.SuperAdmin, UserRoles.Administrator, UserRoles.Coach);
        Options(x => x.WithTags("Trainings"));
    }

    public override async Task HandleAsync(UpdateTrainingRequest request, CancellationToken cancellationToken)
    {
        var trainingId = Route<Guid>("id", isRequired: true);

        var training = await (await TrainingAccess.GetVisibleTrainings(_context, _currentUserService,
                cancellationToken))
            .Include(x => x.Exercises)
            .ThenInclude(x => x.Sets)
            .FirstOrDefaultAsync(x => x.Id == trainingId, cancellationToken);

        if (training is null)
            ThrowError(ErrorCodes.NotFound);

        var client = await _context.Clients.FirstOrDefaultAsync(x => x.Id == request.Client, cancellationToken);

        if (client is null ||
            !await TrainingAccess.CanManageClient(_context, _currentUserService, client.Id, cancellationToken))
            ThrowError(ErrorCodes.NotFound);

        if (!await TrainingValidation.WorkoutsExist(_context, request.Exercises, cancellationToken))
            ThrowError(ErrorCodes.NotValid);

        // A training joins a session only by the client's coach (TrainingAccess.IsCoachOfClient).
        if (request.SessionId is { } joined && joined != Guid.Empty && joined != training.SessionId &&
            !await TrainingAccess.IsCoachOfClient(_context, _currentUserService, client.Id, cancellationToken))
            ThrowError(ErrorCodes.UnauthorizedAction);

        // Records of both clients change when training is moved to another client.
        var previousClientId = training.ClientId;
        var wasRunning = LiveActivityPushJob.IsRunning(training);
        var previousName = training.Name;

        training.Name = request.Name.Trim();
        training.Date = request.Date;
        training.Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        training.Client = client;
        if (request.SessionId is { } sessionId)
            training.SessionId = sessionId == Guid.Empty ? null : sessionId;

        // An ended training is completed ("End" completes it): a form opened before the end,
        // or its autosave, still sends "not completed" and must not undo it.
        var isCompleted = request.IsCompleted || training.EndedAt is not null;

        if (training.IsCompleted != isCompleted)
        {
            training.IsCompleted = isCompleted;
            training.CompletedAt = isCompleted ? training.EndedAt ?? DateTimeOffset.UtcNow : null;
            training.CompletedBy = isCompleted ? _currentUserService.UserId : null;
        }

        // Exercises are replaced, their order comes from the request.
        _context.TrainingExercises.RemoveRange(training.Exercises);
        training.Exercises = TrainingMapper.ToExercises(request.Exercises);

        var result = await _context.SaveChangesAsync(cancellationToken);

        if (result == 0)
            ThrowError(ErrorCodes.SavingError);

        await _personalRecordService.RecalculateForClientsAsync([previousClientId, client.Id], cancellationToken);

        if (request.NotifyClient == true)
            TrainingNotificationJob.Enqueue(client.UserId, training.Id, training.Name, isNew: false);

        // Live Activities show the name and end once the training is completed.
        // Not on every autosave of the form.
        if (training.StartedAt is not null &&
            (previousName != training.Name || wasRunning != LiveActivityPushJob.IsRunning(training)))
            LiveActivityPushJob.Enqueue(training.Id, wasRunning, training.StartedAt, _currentUserService.UserId);

        await _context.Entry(training).Collection(x => x.Exercises).Query()
            .Include(x => x.Workout)
            .Include(x => x.Sets)
            .LoadAsync(cancellationToken);

        await SendAsync(TrainingMapper.ToResponse(training), cancellation: cancellationToken);
    }
}

public sealed class UpdateTrainingValidator : Validator<UpdateTrainingRequest>
{
    public UpdateTrainingValidator()
    {
        RuleFor(x => x.Client).NotEmpty().WithMessage(ErrorCodes.Required);
        RuleFor(x => x.Name).NotEmpty().WithMessage(ErrorCodes.Required)
            .MaximumLength(200).WithMessage(ErrorCodes.NotValid);
        RuleFor(x => x.Date).NotEmpty().WithMessage(ErrorCodes.Required);
        RuleFor(x => x.Note).MaximumLength(2000).WithMessage(ErrorCodes.NotValid);
        RuleForEach(x => x.Exercises).SetValidator(new TrainingExerciseRequestValidator());
    }
}

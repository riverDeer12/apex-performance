using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Services.Interfaces;
using ApexPerformance.API.Utilities.Localization;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Trainings;

public record ImportTrainingsRequest(IFormFile File);

/// <summary>
/// A coach logged in as a client imports their own trainings from an Excel (.xlsx) or CSV file
/// (Numbers: export to one of those). Format: <see cref="TrainingImportFile"/>, rules: <see cref="TrainingImportPlan"/>.
/// Small files, so it runs right away and answers with what was imported and which rows were not.
/// </summary>
public class ImportTrainingsEndpoint : Endpoint<ImportTrainingsRequest, TrainingImportResponse>
{
    private const long MaxFileBytes = 5 * 1024 * 1024;

    private readonly ApexPerformanceContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly IPersonalRecordService _personalRecordService;

    public ImportTrainingsEndpoint(ApexPerformanceContext context, ICurrentUserService currentUserService,
        IPersonalRecordService personalRecordService)
    {
        _context = context;
        _currentUserService = currentUserService;
        _personalRecordService = personalRecordService;
    }

    public override void Configure()
    {
        Post("api/trainings/import");
        Roles(UserRoles.Client);
        Options(x => x.WithTags("Trainings"));
        AllowFileUploads();
    }

    public override async Task HandleAsync(ImportTrainingsRequest request, CancellationToken cancellationToken)
    {
        // Only a coach in their own client profile: other clients' trainings are written by their coach.
        if (!await TrainingAccess.IsCoachInOwnClientProfile(_context, _currentUserService, cancellationToken))
            ThrowError(ErrorCodes.UnauthorizedAction, StatusCodes.Status403Forbidden);

        if (request.File is null || request.File.Length == 0)
            ThrowError(ErrorCodes.Required);

        if (request.File.Length > MaxFileBytes || !TrainingImportFile.IsSupported(request.File.FileName))
            ThrowError(ErrorCodes.NotValid);

        var client = await _context.Clients
            .FirstOrDefaultAsync(x => x.UserId == _currentUserService.UserId, cancellationToken);

        if (client is null)
            ThrowError(ErrorCodes.NotFound);

        List<TrainingImportRow> rows = null!;

        try
        {
            await using var stream = request.File.OpenReadStream();
            rows = TrainingImportFile.Load(stream, request.File.FileName);
        }
        catch (Exception ex)
        {
            ThrowError(ErrorCodes.NotValid + " " + ex.Message);
        }

        if (rows.Count == 0)
            ThrowError(ErrorCodes.Required);

        var workouts = await TrainingImportCatalog.WorkoutsByName(_context, cancellationToken);

        var existing = (await _context.Trainings
                .AsNoTracking()
                .Where(x => x.ClientId == client.Id)
                .Select(x => new { x.Date, x.Name })
                .ToListAsync(cancellationToken))
            .Select(x => TrainingImportPlan.Key(TrainingImportCatalog.LocalDate(x.Date), x.Name))
            .ToHashSet();

        var plan = TrainingImportPlan.Build(rows, workouts, existing, client,
            TrainingImportCatalog.LocalDate(DateTimeOffset.UtcNow), TrainingImportCatalog.ToInstant);

        if (plan.Trainings.Count > 0)
        {
            // Past trainings come in completed, by the coach who imports them.
            foreach (var training in plan.Trainings.Where(x => x.IsCompleted))
                training.CompletedBy = _currentUserService.UserId;

            _context.Trainings.AddRange(plan.Trainings);
            await _context.SaveChangesAsync(cancellationToken);
            await _personalRecordService.RecalculateForClientsAsync([client.Id], cancellationToken);
        }

        await SendAsync(new TrainingImportResponse(plan.Trainings.Count, plan.SkippedCount, plan.Issues),
            cancellation: cancellationToken);
    }
}

/// <summary>The template to fill in: an Excel file with example rows, instructions and the exercise names.</summary>
public class TrainingImportTemplateEndpoint : EndpointWithoutRequest
{
    private readonly ApexPerformanceContext _context;
    private readonly ICurrentUserService _currentUserService;

    public TrainingImportTemplateEndpoint(ApexPerformanceContext context, ICurrentUserService currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public override void Configure()
    {
        Get("api/trainings/import/template");
        Roles(UserRoles.Client);
        Options(x => x.WithTags("Trainings"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        if (!await TrainingAccess.IsCoachInOwnClientProfile(_context, _currentUserService, cancellationToken))
            ThrowError(ErrorCodes.UnauthorizedAction, StatusCodes.Status403Forbidden);

        var names = (await _context.Workouts.AsNoTracking().Select(x => x.Name).ToListAsync(cancellationToken))
            .Select(x => new LocalizedProperty(x).Get(Language.HR))
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!.Trim());

        await SendBytesAsync(TrainingImportFile.Template(names), "Apex_predlozak_treninzi.xlsx",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", cancellation: cancellationToken);
    }
}

public static class TrainingImportCatalog
{
    /// <summary>Exercise name in any language, normalized, → workout id.</summary>
    public static async Task<Dictionary<string, Guid>> WorkoutsByName(ApexPerformanceContext context,
        CancellationToken cancellationToken)
    {
        var workouts = await context.Workouts.AsNoTracking()
            .Select(x => new { x.Id, x.Name })
            .ToListAsync(cancellationToken);

        var byName = new Dictionary<string, Guid>();

        // Croatian names first, so a name that is Croatian for one exercise and English for another
        // means the Croatian one.
        foreach (var language in Enum.GetValues<Language>())
        foreach (var workout in workouts)
            if (new LocalizedProperty(workout.Name).Get(language) is { Length: > 0 } name)
                byName.TryAdd(TrainingImportPlan.NormalizeName(name), workout.Id);

        return byName;
    }

    private static readonly TimeZoneInfo Zagreb =
        TimeZoneInfo.TryFindSystemTimeZoneById("Europe/Zagreb", out var zone) ? zone
        : TimeZoneInfo.TryFindSystemTimeZoneById("Central European Standard Time", out zone) ? zone
        : TimeZoneInfo.Utc;

    public static DateOnly LocalDate(DateTimeOffset instant)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Zagreb).DateTime);

    public static DateTimeOffset ToInstant(DateOnly date, TimeOnly time)
    {
        var local = date.ToDateTime(time);
        return new DateTimeOffset(local, Zagreb.GetUtcOffset(local));
    }
}

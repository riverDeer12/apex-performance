using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Database.Entities.Catalog;
using ApexPerformance.API.Features.Appointments;
using ApexPerformance.API.Features.Appointments.AppointmentRequests;
using ApexPerformance.API.Services.Implementation;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using Hangfire;
using Hangfire.SqlServer;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace ApexPerformance.Tests;

/// <summary>
/// Runs only when <c>APEX_TEST_SQLSERVER</c> holds a connection string to a SQL Server meant for
/// tests (e.g. a local container); otherwise the test is reported as skipped, so the deploy runner
/// (which has no such variable) never fails or touches a database. The test makes its own database,
/// <c>ApexRaceTest_&lt;guid&gt;</c>, whatever the connection string names, and drops it afterwards.
/// Never point it at the server of the application's test or production database.
/// </summary>
public sealed class SqlServerFactAttribute : FactAttribute
{
    public const string Variable = "APEX_TEST_SQLSERVER";

    public SqlServerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
            Skip = $"{Variable} is not set: no SQL Server for concurrency tests.";
    }
}

/// <summary>A throwaway database for one test class, with the lookup rows the appointment flows read.</summary>
public sealed class RaceDatabase : IDisposable
{
    public string ConnectionString { get; }
    public Guid StaffUserId { get; }

    private readonly JobStorage? _previousJobStorage;

    public RaceDatabase()
    {
        var server = Environment.GetEnvironmentVariable(SqlServerFactAttribute.Variable);

        if (string.IsNullOrWhiteSpace(server))
            return;

        ConnectionString = new SqlConnectionStringBuilder(server)
        {
            InitialCatalog = $"ApexRaceTest_{Guid.NewGuid():N}",
            TrustServerCertificate = true,
            // Enough connections for both sides of every race.
            MaxPoolSize = 50
        }.ConnectionString;

        using var context = Create();
        context.Database.EnsureCreated();

        foreach (var name in new[]
                 {
                     BusinessStatuses.Pending, BusinessStatuses.Approved, BusinessStatuses.InProgress,
                     BusinessStatuses.Declined, BusinessStatuses.Canceled
                 })
        {
            context.AppointmentStatuses.Add(new AppointmentStatus { Id = Guid.NewGuid(), Name = name, Description = "" });
            context.AppointmentRequestStatuses.Add(
                new AppointmentRequestStatus { Id = Guid.NewGuid(), Name = name, Description = "" });
        }

        context.AppointmentRequestTypes.Add(new AppointmentRequestType
            { Id = Guid.NewGuid(), Name = BusinessActions.CancelationRequest, Description = "" });
        context.AppointmentTypes.Add(new AppointmentType { Id = Guid.NewGuid(), Name = "Personal", Description = "" });

        var staff = User.Init("race-admin", "test-password", "race-admin@example.com");
        staff.Id = Guid.NewGuid();
        context.Users.Add(staff);
        StaffUserId = staff.Id;

        // Without the audit of SaveChangesAsync.
        context.SaveChanges();

        // The cancel endpoint enqueues its notifications; they wait in this database, nothing runs them.
        try { _previousJobStorage = JobStorage.Current; } catch (InvalidOperationException) { }
        JobStorage.Current = new SqlServerStorage(ConnectionString,
            new SqlServerStorageOptions { PrepareSchemaIfNecessary = true });
    }

    public ApexPerformanceContext Create(params IInterceptor[] interceptors)
    {
        var options = new DbContextOptionsBuilder<ApexPerformanceContext>()
            .UseSqlServer(ConnectionString)
            .AddInterceptors(interceptors)
            .Options;

        return new ApexPerformanceContext(options, new Staff(StaffUserId));
    }

    public void Dispose()
    {
        if (ConnectionString is null)
            return;

        JobStorage.Current = _previousJobStorage;
        SqlConnection.ClearAllPools();

        var master = new SqlConnectionStringBuilder(ConnectionString) { InitialCatalog = "master" };
        var name = new SqlConnectionStringBuilder(ConnectionString).InitialCatalog;

        using var connection = new SqlConnection(master.ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            $"ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}];";
        command.ExecuteNonQuery();
    }

    public sealed class Staff(Guid userId) : ICurrentUserService
    {
        public Guid UserId => userId;
        public bool LoggedUserHasRole(string requiredRole) => requiredRole == UserRoles.SuperAdmin;
    }
}

[CollectionDefinition(nameof(RaceCollection), DisableParallelization = true)]
public class RaceCollection : ICollectionFixture<RaceDatabase>;

/// <summary>
/// Two requests that cancel the same appointment at the same moment, each with its own
/// DbContext on a real SQL Server, give the clients' credits back once (see AppointmentLock).
/// Each side waits before saving the appointment until the other has read it too (or a moment
/// has passed), so without the lock both decide on the same "Approved" status.
/// </summary>
[Collection(nameof(RaceCollection))]
public class AppointmentConcurrencyTests
{
    private readonly RaceDatabase _db;

    public AppointmentConcurrencyTests(RaceDatabase db) => _db = db;

    /// <summary>Counts the refunds of all sides and lets the real <see cref="ClientService"/> make them.</summary>
    private class CountingClientService : DispatchProxy
    {
        private IClientService _inner = null!;
        private StrongBox<int> _refunds = null!;

        public static IClientService Wrap(IClientService inner, StrongBox<int> refunds)
        {
            var proxy = Create<IClientService, CountingClientService>();
            var self = (CountingClientService)(object)proxy;
            self._inner = inner;
            self._refunds = refunds;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IClientService.AddClientsCredits))
                Interlocked.Increment(ref _refunds.Value);

            try
            {
                return targetMethod.Invoke(_inner, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                throw ex.InnerException;
            }
        }
    }

    /// <summary>Holds the first save of a changed appointment until both sides got there.</summary>
    private sealed class MeetBeforeAppointmentSave(Barrier barrier) : SaveChangesInterceptor
    {
        private bool _met;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var changesAppointment = eventData.Context!.ChangeTracker.Entries<Appointment>()
                .Any(x => x.State == EntityState.Modified);

            if (changesAppointment && !_met)
            {
                _met = true;
                // With the lock the other side waits for this one, so this only waits a moment.
                await Task.Run(() => barrier.SignalAndWait(TimeSpan.FromSeconds(8)), cancellationToken);
            }

            return result;
        }
    }

    private sealed record Seeded(Guid AppointmentId, Guid ClientId, Guid FirstRequestId, Guid SecondRequestId);

    private Seeded Seed(int credits)
    {
        using var context = _db.Create();

        var user = User.Init($"race-client-{Guid.NewGuid():N}", "test-password", "client@example.com");
        user.Id = Guid.NewGuid();

        var client = new Client
        {
            Id = Guid.NewGuid(), UserId = user.Id, FirstName = "Ana", LastName = "Horvat",
            Email = "ana@example.com", Phone = "", Credits = credits
        };

        var appointment = new Appointment
        {
            Id = Guid.NewGuid(),
            StartTime = DateTimeOffset.UtcNow.AddDays(2),
            EndTime = DateTimeOffset.UtcNow.AddDays(2).AddHours(1),
            AppointmentType = context.AppointmentTypes.Single(),
            AppointmentStatus = context.AppointmentStatuses.Single(x => x.Name == BusinessStatuses.Approved),
            TimeSlot = new TimeSlot { Id = Guid.NewGuid() },
            Clients = [],
            Coaches = []
        };
        appointment.Clients.Add(new ClientAppointment { Client = client, Appointment = appointment });

        AppointmentRequest Request() => new()
        {
            Id = Guid.NewGuid(),
            Client = client,
            Appointment = appointment,
            AppointmentRequestType = context.AppointmentRequestTypes.Single(),
            AppointmentRequestStatus =
                context.AppointmentRequestStatuses.Single(x => x.Name == BusinessStatuses.Pending),
            Comment = "Ne mogu doći."
        };

        var first = Request();
        var second = Request();

        context.Users.Add(user);
        context.AddRange(appointment, first, second);
        context.SaveChanges();

        return new Seeded(appointment.Id, client.Id, first.Id, second.Id);
    }

    private static IEmailService Email() => RecordingProxy<IEmailService>.Create().Fake;

    private Func<Task> ApproveRequest(Guid requestId, Barrier barrier, StrongBox<int> refunds) => async () =>
    {
        await using var context = _db.Create(new MeetBeforeAppointmentSave(barrier));
        var endpoint = Factory.Create<ApproveAppointmentRequestEndpoint>(
            ctx => ctx.Request.RouteValues["id"] = requestId.ToString(),
            context, CountingClientService.Wrap(new ClientService(context, Email()), refunds));
        await endpoint.HandleAsync(CancellationToken.None);
    };

    private Func<Task> CancelDirectly(Guid appointmentId, Barrier barrier, StrongBox<int> refunds) => async () =>
    {
        await using var context = _db.Create(new MeetBeforeAppointmentSave(barrier));
        // The endpoint resolves the logged-in user (staff) from the request's services.
        var http = new DefaultHttpContext();
        http.AddTestServices(s => s.AddSingleton<ICurrentUserService>(new RaceDatabase.Staff(_db.StaffUserId)));
        http.Request.RouteValues["id"] = appointmentId.ToString();
        var endpoint = Factory.Create<CancelAppointmentEndpoint>(http,
            context, CountingClientService.Wrap(new ClientService(context, Email()), refunds), Email(),
            RecordingProxy<INotificationService>.Create().Fake);
        await endpoint.HandleAsync(CancellationToken.None);
    };

    private static bool _warm;

    /// <summary>
    /// Runs both flows once, one after the other, on an appointment of their own: the first run of
    /// a code path (JIT, first queries) is slow enough that the two sides of a race would not meet.
    /// </summary>
    private async Task WarmUp()
    {
        // Creating endpoints reads FastEndpoints' services through its resolver.
        Factory.RegisterTestServices(s => s.AddHttpContextAccessor());

        if (_warm)
            return;

        var seeded = Seed(credits: 4);
        using var alone = new Barrier(1);
        var refunds = new StrongBox<int>();

        await Race(ApproveRequest(seeded.FirstRequestId, alone, refunds));
        await Race(CancelDirectly(seeded.AppointmentId, alone, refunds));

        _warm = true;
    }

    /// <summary>Both at once; the error of each side, or null when it went through.</summary>
    private static async Task<Exception?[]> Race(params Func<Task>[] sides)
    {
        var results = await Task.WhenAll(sides.Select(side => Task.Run(async () =>
        {
            try
            {
                await side();
                return (Exception?)null;
            }
            catch (Exception ex)
            {
                return ex;
            }
        })));

        return results;
    }

    private (int Credits, string AppointmentStatus, string[] RequestStatuses) Read(Seeded seeded)
    {
        using var context = _db.Create();

        var credits = context.Clients.Where(x => x.Id == seeded.ClientId).Select(x => x.Credits).Single();
        var status = context.Appointments.Where(x => x.Id == seeded.AppointmentId)
            .Select(x => x.AppointmentStatus.Name).Single();
        var requests = context.AppointmentRequests
            .Where(x => x.Id == seeded.FirstRequestId || x.Id == seeded.SecondRequestId)
            .OrderBy(x => x.Id == seeded.FirstRequestId ? 0 : 1)
            .Select(x => x.AppointmentRequestStatus.Name).ToArray();

        return (credits, status, requests);
    }

    private static bool IsAlreadyChanged(Exception? error)
        => error is ValidationFailureException failure &&
           failure.Failures!.Any(x => x.ErrorMessage.Contains(ErrorCodes.AlreadyChanged));

    private static string Describe(Exception?[] errors)
        => string.Join(" | ", errors.Select(e => e is null ? "ok" : $"{e.GetType().Name}: {e.Message}"));

    [SqlServerFact]
    public async Task Same_request_approved_twice_at_once_gives_the_credit_back_once()
    {
        await WarmUp();
        var seeded = Seed(credits: 4);
        using var barrier = new Barrier(2);
        var refunds = new StrongBox<int>();

        var errors = await Race(ApproveRequest(seeded.FirstRequestId, barrier, refunds),
            ApproveRequest(seeded.FirstRequestId, barrier, refunds));

        var (credits, status, requests) = Read(seeded);

        Assert.True(refunds.Value == 1 && credits == 5,
            $"Refunds {refunds.Value}, credits {credits}; expected one refund and 5 credits. Sides: {Describe(errors)}");
        Assert.Equal(BusinessStatuses.Canceled, status);
        Assert.Equal(BusinessStatuses.Approved, requests[0]);
        // Exactly one side went through; the other found the request already approved.
        Assert.Single(errors, e => e is null);
        Assert.Single(errors, IsAlreadyChanged);

        // The change history is still written, with the change, in the same transaction.
        using var context = _db.Create();
        Assert.True(context.AuditLogs.Any(x => x.EntityType == nameof(Appointment) &&
                                               x.EntityId == seeded.AppointmentId.ToString()));
        Assert.True(context.AuditLogs.Any(x => x.EntityType == nameof(Client) &&
                                               x.EntityId == seeded.ClientId.ToString()));
    }

    [SqlServerFact]
    public async Task Two_cancelation_requests_of_one_appointment_approved_at_once_give_the_credit_back_once()
    {
        await WarmUp();
        var seeded = Seed(credits: 4);
        using var barrier = new Barrier(2);
        var refunds = new StrongBox<int>();

        var errors = await Race(ApproveRequest(seeded.FirstRequestId, barrier, refunds),
            ApproveRequest(seeded.SecondRequestId, barrier, refunds));

        var (credits, status, requests) = Read(seeded);

        Assert.True(refunds.Value == 1 && credits == 5,
            $"Refunds {refunds.Value}, credits {credits}; expected one refund and 5 credits. Sides: {Describe(errors)}");
        Assert.Equal(BusinessStatuses.Canceled, status);
        // Both requests are answered; only the first cancelation gave the credit back.
        Assert.All(requests, x => Assert.Equal(BusinessStatuses.Approved, x));
        Assert.All(errors, Assert.Null);
    }

    [SqlServerFact]
    public async Task Request_approved_while_the_coach_cancels_directly_gives_the_credit_back_once()
    {
        await WarmUp();
        var seeded = Seed(credits: 4);
        using var barrier = new Barrier(2);
        var refunds = new StrongBox<int>();

        var errors = await Race(ApproveRequest(seeded.FirstRequestId, barrier, refunds),
            CancelDirectly(seeded.AppointmentId, barrier, refunds));

        var (credits, status, _) = Read(seeded);

        // A side may only find the appointment already canceled, never fail otherwise.
        Assert.True(errors.All(e => e is null || IsAlreadyChanged(e)), Describe(errors));

        Assert.True(refunds.Value == 1 && credits == 5,
            $"Refunds {refunds.Value}, credits {credits}; expected one refund and 5 credits. Sides: {Describe(errors)}");
        Assert.Equal(BusinessStatuses.Canceled, status);
    }

    [SqlServerFact]
    public async Task Failing_refund_leaves_the_request_and_the_appointment_unchanged()
    {
        await WarmUp();
        var seeded = Seed(credits: 4);

        var (failingClientService, recorder) = RecordingProxy<IClientService>.Create();
        recorder.Throw = new Exception(ErrorCodes.SavingError);

        await using (var context = _db.Create())
        {
            var endpoint = Factory.Create<ApproveAppointmentRequestEndpoint>(
                ctx => ctx.Request.RouteValues["id"] = seeded.FirstRequestId.ToString(),
                context, failingClientService);

            await Assert.ThrowsAsync<Exception>(() => endpoint.HandleAsync(CancellationToken.None));
        }

        var (credits, status, requests) = Read(seeded);

        // The refund failed after the request and the appointment were saved: all of it is rolled back.
        Assert.Equal(4, credits);
        Assert.Equal(BusinessStatuses.Approved, status);
        Assert.Equal(BusinessStatuses.Pending, requests[0]);
    }
}

using ApexPerformance.API.BackgroundJobs;
using Microsoft.Extensions.Logging.Abstractions;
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

/// <summary>The <see cref="SqlServerFactAttribute"/> for theories: skipped without <c>APEX_TEST_SQLSERVER</c>.</summary>
public sealed class SqlServerTheoryAttribute : TheoryAttribute
{
    public SqlServerTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SqlServerFactAttribute.Variable)))
            Skip = $"{SqlServerFactAttribute.Variable} is not set: no SQL Server for concurrency tests.";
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
        context.AppointmentRequestTypes.Add(new AppointmentRequestType
            { Id = Guid.NewGuid(), Name = BusinessActions.JoinRequest, Description = "" });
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

    /// <summary>Where the two sides of an ordered race signal each other.</summary>
    private sealed class SaveTurn
    {
        public readonly ManualResetEventSlim FirstArrived = new();
        public readonly ManualResetEventSlim SecondArrived = new();
        public readonly ManualResetEventSlim FirstSaved = new();
    }

    /// <summary>
    /// Both sides read the appointment before either saves it; then the side marked first saves
    /// it before the other. Without the lock that fixes the order of the two saves. With the lock
    /// the side that got it first doesn't meet the other (it waits for the lock) and goes on after
    /// a moment; the other then reads what the first committed.
    /// </summary>
    private sealed class OrderedAppointmentSave(SaveTurn turn, bool first, Type? entity = null) : SaveChangesInterceptor
    {
        private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
        private bool _held;
        private bool _signalled;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var changed = entity ?? typeof(Appointment);
            var changesAppointment = eventData.Context!.ChangeTracker.Entries()
                .Any(x => x.State == EntityState.Modified && x.Metadata.ClrType == changed);

            if (changesAppointment && !_held)
            {
                _held = true;
                await Task.Run(() =>
                {
                    if (first)
                    {
                        turn.FirstArrived.Set();
                        turn.SecondArrived.Wait(Wait);
                    }
                    else
                    {
                        turn.SecondArrived.Set();
                        turn.FirstArrived.Wait(Wait);
                        turn.FirstSaved.Wait(Wait);
                    }
                }, cancellationToken);
            }

            return result;
        }

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            Signal();
            return base.SavedChangesAsync(eventData, result, cancellationToken);
        }

        public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData,
            CancellationToken cancellationToken = default)
        {
            Signal();
            return base.SaveChangesFailedAsync(eventData, cancellationToken);
        }

        private void Signal()
        {
            if (first && _held && !_signalled)
            {
                _signalled = true;
                turn.FirstSaved.Set();
            }
        }
    }

    private sealed record Seeded(Guid AppointmentId, Guid ClientId, Guid FirstRequestId, Guid SecondRequestId);

    private Seeded Seed(int credits, string status = BusinessStatuses.Approved, DateTimeOffset? start = null)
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
            StartTime = start ?? DateTimeOffset.UtcNow.AddDays(2),
            EndTime = DateTimeOffset.UtcNow.AddDays(2).AddHours(1),
            AppointmentType = context.AppointmentTypes.Single(),
            AppointmentStatus = context.AppointmentStatuses.Single(x => x.Name == status),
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
            AppointmentRequestType =
                context.AppointmentRequestTypes.Single(x => x.Name == BusinessActions.CancelationRequest),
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

    private Func<Task> ApproveRequest(Guid requestId, Barrier barrier, StrongBox<int> refunds)
        => ApproveRequest(requestId, new MeetBeforeAppointmentSave(barrier), refunds);

    private Func<Task> ApproveRequest(Guid requestId, IInterceptor interceptor, StrongBox<int> refunds) => async () =>
    {
        await using var context = _db.Create(interceptor);
        var endpoint = Factory.Create<ApproveAppointmentRequestEndpoint>(
            ctx => ctx.Request.RouteValues["id"] = requestId.ToString(),
            context, CountingClientService.Wrap(new ClientService(context, Email()), refunds));
        await endpoint.HandleAsync(CancellationToken.None);
    };

    private Func<Task> CancelDirectly(Guid appointmentId, Barrier barrier, StrongBox<int> refunds)
        => CancelDirectly(appointmentId, new MeetBeforeAppointmentSave(barrier), refunds);

    /// <summary>The endpoints resolve the logged-in user (staff) and a logger from the request's services.</summary>
    private DefaultHttpContext Http(Guid appointmentId)
    {
        var http = new DefaultHttpContext();
        http.AddTestServices(s => s
            .AddLogging()
            .AddSingleton<ICurrentUserService>(new RaceDatabase.Staff(_db.StaffUserId)));
        http.Request.RouteValues["id"] = appointmentId.ToString();
        return http;
    }

    private Func<Task> CancelDirectly(Guid appointmentId, IInterceptor interceptor, StrongBox<int> refunds) => async () =>
    {
        await using var context = _db.Create(interceptor);
        var http = Http(appointmentId);
        var endpoint = Factory.Create<CancelAppointmentEndpoint>(http,
            context, CountingClientService.Wrap(new ClientService(context, Email()), refunds), Email(),
            RecordingProxy<INotificationService>.Create().Fake);
        await endpoint.HandleAsync(CancellationToken.None);
    };

    private Func<Task> Progress(Guid appointmentId, IInterceptor interceptor) => async () =>
    {
        await using var context = _db.Create(interceptor);
        var endpoint = Factory.Create<ProgressAppointmentEndpoint>(Http(appointmentId), context);
        await endpoint.HandleAsync(CancellationToken.None);
    };

    private Func<Task> Approve(Guid appointmentId, IInterceptor interceptor, StrongBox<int> refunds,
        IEmailService? clientEmail = null) => async () =>
    {
        await using var context = _db.Create(interceptor);
        var endpoint = Factory.Create<ApproveAppointmentEndpoint>(Http(appointmentId), context, Email(),
            CountingClientService.Wrap(new ClientService(context, clientEmail ?? Email()), refunds),
            new AppointmentService(context, Email()));
        await endpoint.HandleAsync(CancellationToken.None);
    };

    /// <summary>
    /// The side that should save second starts a moment later, so with the lock the first one takes
    /// it first and the second waits for it, then changes the row the first has just committed.
    /// </summary>
    private static Func<Task> Later(Func<Task> side) => async () =>
    {
        await Task.Delay(300);
        await side();
    };

    private Func<Task> DeclineRequest(Guid requestId) => async () =>
    {
        await using var context = _db.Create();
        var endpoint = Factory.Create<DeclineAppointmentRequestEndpoint>(
            ctx => ctx.Request.RouteValues["id"] = requestId.ToString(), context);
        await endpoint.HandleAsync(CancellationToken.None);
    };

    private Func<Task> DeclineExpired(IInterceptor interceptor) => async () =>
    {
        await using var context = _db.Create(interceptor);
        await new DeclineExpiredRequestsJob(context, NullLogger<DeclineExpiredRequestsJob>.Instance).Run();
    };

    /// <summary>Fails the save that takes the clients' credits.</summary>
    private sealed class FailCreditsSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<Client>().Any(x => x.State == EntityState.Modified))
                throw new InvalidOperationException("Credits not saved (test).");

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed record SeededJoin(Guid AppointmentId, Guid JoinerId, Guid RequestId);

    /// <summary>An approved appointment with one client, and another client asking to join it.</summary>
    private SeededJoin SeedJoin(int credits, string requestStatus = BusinessStatuses.Pending)
    {
        var seeded = Seed(credits: 10);
        using var context = _db.Create();

        var user = User.Init($"race-joiner-{Guid.NewGuid():N}", "test-password", "joiner@example.com");
        user.Id = Guid.NewGuid();

        var joiner = new Client
        {
            Id = Guid.NewGuid(), UserId = user.Id, FirstName = "Iva", LastName = "Kovač",
            Email = "iva@example.com", Phone = "", Credits = credits
        };

        var request = new AppointmentRequest
        {
            Id = Guid.NewGuid(),
            Client = joiner,
            Appointment = context.Appointments.Single(x => x.Id == seeded.AppointmentId),
            AppointmentRequestType =
                context.AppointmentRequestTypes.Single(x => x.Name == BusinessActions.JoinRequest),
            AppointmentRequestStatus = context.AppointmentRequestStatuses.Single(x => x.Name == requestStatus),
            Comment = "Mogu li se pridružiti?"
        };

        context.Users.Add(user);
        context.AddRange(joiner, request);
        context.SaveChanges();

        return new SeededJoin(seeded.AppointmentId, joiner.Id, request.Id);
    }

    private (int Credits, int Joined, string RequestStatus) ReadJoin(SeededJoin seeded)
    {
        using var context = _db.Create();
        return (
            context.Clients.Single(x => x.Id == seeded.JoinerId).Credits,
            context.ClientAppointments.Count(x => x.ClientId == seeded.JoinerId && x.AppointmentId == seeded.AppointmentId),
            context.AppointmentRequests.Where(x => x.Id == seeded.RequestId)
                .Select(x => x.AppointmentRequestStatus.Name).Single());
    }

    private Func<Task> Join(Guid requestId, IInterceptor interceptor, IClientService? clientService = null)
        => async () =>
        {
            await using var context = _db.Create(interceptor);
            var endpoint = Factory.Create<JoinAppointmentEndpoint>(Http(requestId), Email(), context,
                clientService ?? new ClientService(context, Email()));
            await endpoint.HandleAsync(CancellationToken.None);
        };

    private Func<Task> ApproveJoinRequest(Guid requestId, IInterceptor interceptor) => async () =>
    {
        await using var context = _db.Create(interceptor);
        var endpoint = Factory.Create<ApproveAppointmentRequestEndpoint>(Http(requestId), context,
            new ClientService(context, Email()));
        await endpoint.HandleAsync(CancellationToken.None);
    };

    /// <summary>One client in two pending appointments.</summary>
    private (Guid First, Guid Second, Guid ClientId) SeedTwoAppointmentsOfOneClient(int credits)
    {
        var first = Seed(credits, BusinessStatuses.Pending);
        var second = Seed(credits: 0, BusinessStatuses.Pending);

        using var context = _db.Create();
        // The second appointment gets the first one's client instead of its own.
        context.ClientAppointments.Remove(context.ClientAppointments.Single(x => x.AppointmentId == second.AppointmentId));
        context.ClientAppointments.Add(new ClientAppointment
        {
            ClientId = first.ClientId, AppointmentId = second.AppointmentId,
            Client = context.Clients.Single(x => x.Id == first.ClientId),
            Appointment = context.Appointments.Single(x => x.Id == second.AppointmentId)
        });
        context.SaveChanges();

        return (first.AppointmentId, second.AppointmentId, first.ClientId);
    }

    private (int Credits, string First, string Second) ReadTwo((Guid First, Guid Second, Guid ClientId) seeded)
    {
        using var context = _db.Create();
        string Status(Guid id) => context.Appointments.Where(x => x.Id == id).Select(x => x.AppointmentStatus.Name).Single();
        return (context.Clients.Single(x => x.Id == seeded.ClientId).Credits, Status(seeded.First), Status(seeded.Second));
    }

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

        var pending = Seed(credits: 4, BusinessStatuses.Pending);
        await Race(Approve(pending.AppointmentId, new MeetBeforeAppointmentSave(alone), refunds));
        await Race(Progress(pending.AppointmentId, new MeetBeforeAppointmentSave(alone)));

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

    /// <summary>ErrorCodes.NotEnoughCredits, written out so these tests also build on code from before it.</summary>
    private static bool IsNotEnoughCredits(Exception? error)
        => error is ValidationFailureException failure &&
           failure.Failures!.Any(x => x.ErrorMessage.Contains("1306"));

    private static bool IsAlreadyChanged(Exception? error)
        => error is ValidationFailureException failure &&
           failure.Failures!.Any(x => x.ErrorMessage.Contains(ErrorCodes.AlreadyChanged));

    private static string Describe(Exception?[] errors)
        => string.Join(" | ", errors.Select(e => e is null
            ? "ok"
            : $"{e.GetType().Name}: {e.Message}" + (e.InnerException is { } inner ? $" ({inner.Message})" : "")));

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

    /// <summary>
    /// Starting and cancelling an approved appointment at once, in both orders of their saves. Before
    /// the lock, a start saved after the cancelation put "InProgress" back over "Canceled", and
    /// cancelling it again gave the credit back a second time. A start after the cancelation finds
    /// it canceled; a cancelation after the start cancels the started appointment.
    /// </summary>
    [SqlServerTheory]
    [InlineData("cancel saves first")]
    [InlineData("start saves first")]
    public async Task Start_and_cancel_at_once_end_canceled_with_one_refund_even_when_canceled_again(string order)
    {
        await WarmUp();
        var seeded = Seed(credits: 4);
        var refunds = new StrongBox<int>();
        var turn = new SaveTurn();
        var cancelFirst = order == "cancel saves first";

        var cancel = CancelDirectly(seeded.AppointmentId, new OrderedAppointmentSave(turn, first: cancelFirst), refunds);
        var start = Progress(seeded.AppointmentId, new OrderedAppointmentSave(turn, first: !cancelFirst));

        var errors = cancelFirst ? await Race(cancel, Later(start)) : await Race(Later(cancel), start);

        var (_, statusAfterRace, _) = Read(seeded);

        // Cancelling it again afterwards gives nothing back.
        using var alone = new Barrier(1);
        var again = await Race(CancelDirectly(seeded.AppointmentId, alone, refunds));

        var (credits, status, _) = Read(seeded);

        Assert.True(refunds.Value == 1 && credits == 5,
            $"{order}: refunds {refunds.Value}, credits {credits}, status after the race {statusAfterRace}; " +
            $"expected one refund and 5 credits. Sides: {Describe(errors)}; again: {Describe(again)}");
        Assert.Equal(BusinessStatuses.Canceled, statusAfterRace);
        Assert.Equal(BusinessStatuses.Canceled, status);
        Assert.True(errors.All(e => e is null || IsAlreadyChanged(e)), Describe(errors));
        Assert.True(IsAlreadyChanged(again[0]), Describe(again));

        // Canceled after the start: the cancelation went through and gave the credit back itself.
        if (!cancelFirst)
            Assert.Null(errors[0]);
    }

    /// <summary>
    /// Approving (which takes the credit) and cancelling a pending appointment at once, in both orders
    /// of their saves. Either way the appointment ends canceled with the credits the client had:
    /// approved then canceled takes the credit and gives it back; canceled first can't be approved.
    /// Before the lock the cancelation, deciding on "Pending", gave nothing back for the credit the
    /// approval had just taken, or the approval put "Approved" back over "Canceled".
    /// </summary>
    [SqlServerTheory]
    [InlineData("approve saves first")]
    [InlineData("cancel saves first")]
    public async Task Approve_and_cancel_at_once_end_canceled_with_the_credits_unchanged(string order)
    {
        await WarmUp();
        var seeded = Seed(credits: 4, BusinessStatuses.Pending);
        var refunds = new StrongBox<int>();
        var turn = new SaveTurn();
        var approveFirst = order == "approve saves first";

        var approve = Approve(seeded.AppointmentId, new OrderedAppointmentSave(turn, first: approveFirst), refunds);
        var cancel = CancelDirectly(seeded.AppointmentId, new OrderedAppointmentSave(turn, first: !approveFirst), refunds);

        var errors = approveFirst ? await Race(approve, Later(cancel)) : await Race(cancel, Later(approve));

        var (credits, status, _) = Read(seeded);

        Assert.True(credits == 4 && status == BusinessStatuses.Canceled,
            $"{order}: credits {credits}, status {status}, refunds {refunds.Value}; expected 4 credits and " +
            $"Canceled. Sides: {Describe(errors)}");
        Assert.True(errors.All(e => e is null || IsAlreadyChanged(e)), Describe(errors));

        // Canceled after the approval: the cancelation went through and gave the taken credit back.
        if (approveFirst)
            Assert.True(errors[0] is null && errors[1] is null && refunds.Value == 1, Describe(errors));
    }

    [SqlServerFact]
    public async Task Approved_request_is_not_declined_afterwards()
    {
        await WarmUp();
        var seeded = Seed(credits: 4);
        var refunds = new StrongBox<int>();
        using var alone = new Barrier(1);

        Assert.All(await Race(ApproveRequest(seeded.FirstRequestId, alone, refunds)), Assert.Null);
        var declined = await Race(DeclineRequest(seeded.FirstRequestId));

        var (credits, status, requests) = Read(seeded);

        Assert.True(IsAlreadyChanged(declined[0]), Describe(declined));
        Assert.Equal(BusinessStatuses.Approved, requests[0]);
        Assert.Equal(BusinessStatuses.Canceled, status);
        Assert.Equal(5, credits);
    }

    /// <summary>
    /// The expiry job declines a pending appointment that has started while the coach approves it.
    /// Before the lock the job, having read "Pending", put "Declined" over the approval, and the
    /// credit the approval took stayed taken.
    /// </summary>
    [SqlServerFact]
    public async Task Expiry_job_does_not_decline_an_appointment_approved_meanwhile()
    {
        await WarmUp();
        var seeded = Seed(credits: 4, BusinessStatuses.Pending, start: DateTimeOffset.UtcNow.AddMinutes(-5));
        var refunds = new StrongBox<int>();
        var turn = new SaveTurn();

        var errors = await Race(
            Approve(seeded.AppointmentId, new OrderedAppointmentSave(turn, first: true), refunds),
            Later(DeclineExpired(new OrderedAppointmentSave(turn, first: false))));

        var (credits, status, _) = Read(seeded);

        Assert.True(status == BusinessStatuses.Approved && credits == 3,
            $"status {status}, credits {credits}; expected Approved with the credit taken. Sides: {Describe(errors)}");
        Assert.All(errors, Assert.Null);
    }

    /// <summary>
    /// The expiry job declines a pending cancelation request of a started appointment while the coach
    /// approves it. Before the lock the job, having read "Pending", left the request "Declined"
    /// although the appointment was canceled and the credit given back.
    /// </summary>
    [SqlServerFact]
    public async Task Expiry_job_does_not_decline_a_cancelation_request_approved_meanwhile()
    {
        await WarmUp();
        var seeded = Seed(credits: 4, start: DateTimeOffset.UtcNow.AddMinutes(-5));
        var refunds = new StrongBox<int>();
        var turn = new SaveTurn();

        var errors = await Race(
            ApproveRequest(seeded.FirstRequestId,
                new OrderedAppointmentSave(turn, first: true, typeof(AppointmentRequest)), refunds),
            Later(DeclineExpired(new OrderedAppointmentSave(turn, first: false, typeof(AppointmentRequest)))));

        var (credits, status, requests) = Read(seeded);

        Assert.True(requests[0] == BusinessStatuses.Approved && status == BusinessStatuses.Canceled && credits == 5,
            $"request {requests[0]}, appointment {status}, credits {credits}, refunds {refunds.Value}; expected the " +
            $"request Approved, the appointment Canceled and 5 credits. Sides: {Describe(errors)}");
        Assert.Equal(1, refunds.Value);
        Assert.All(errors, Assert.Null);
    }

    /// <summary>
    /// Approving takes the credit; when that fails nothing is committed, so the client is not told
    /// they have one credit left. Before, the low credits email went out before the credits were saved.
    /// </summary>
    [SqlServerFact]
    public async Task Failing_credit_charge_sends_no_low_credits_email_and_leaves_the_appointment_pending()
    {
        await WarmUp();
        var seeded = Seed(credits: 2, BusinessStatuses.Pending);
        var (email, recorder) = RecordingProxy<IEmailService>.Create();

        var errors = await Race(Approve(seeded.AppointmentId, new FailCreditsSave(), new StrongBox<int>(), email));

        var (credits, status, _) = Read(seeded);

        Assert.NotNull(errors[0]);
        Assert.Equal(BusinessStatuses.Pending, status);
        Assert.Equal(2, credits);
        Assert.DoesNotContain(recorder.Calls, call => call.Method == nameof(IEmailService.SendLowCreditsAlertEmail));
    }

    [SqlServerFact]
    public async Task Approval_down_to_the_last_credit_sends_the_low_credits_email_once()
    {
        await WarmUp();
        var seeded = Seed(credits: 2, BusinessStatuses.Pending);
        var (email, recorder) = RecordingProxy<IEmailService>.Create();
        using var alone = new Barrier(1);

        var errors = await Race(Approve(seeded.AppointmentId, new MeetBeforeAppointmentSave(alone),
            new StrongBox<int>(), email));

        var (credits, status, _) = Read(seeded);

        Assert.All(errors, Assert.Null);
        Assert.Equal(BusinessStatuses.Approved, status);
        Assert.Equal(1, credits);
        Assert.Single(recorder.Calls, call => call.Method == nameof(IEmailService.SendLowCreditsAlertEmail));
    }

    /// <summary>
    /// The same join request approved at once through both endpoints that approve it. The client
    /// joins once and pays one credit; the other approval is told it is already changed. Before,
    /// the other one failed on the database's key (the client's row was there twice) after
    /// approve saved the request on its own.
    /// </summary>
    [SqlServerFact]
    public async Task Join_request_approved_twice_at_once_joins_the_client_once()
    {
        await WarmUp();
        var seeded = SeedJoin(credits: 4);
        using var barrier = new Barrier(2);

        var errors = await Race(
            Join(seeded.RequestId, new MeetBeforeAppointmentSave(barrier)),
            ApproveJoinRequest(seeded.RequestId, new MeetBeforeAppointmentSave(barrier)));

        var (credits, joined, status) = ReadJoin(seeded);

        Assert.True(joined == 1 && credits == 3 && status == BusinessStatuses.Approved,
            $"joined {joined}, credits {credits}, request {status}; expected joined once, 3 credits, Approved. " +
            $"Sides: {Describe(errors)}");
        Assert.Single(errors, e => e is null);
        Assert.Single(errors, IsAlreadyChanged);
    }

    [SqlServerFact]
    public async Task Declined_join_request_is_not_approved_afterwards()
    {
        await WarmUp();
        var seeded = SeedJoin(credits: 4, BusinessStatuses.Declined);
        using var alone = new Barrier(1);

        var errors = await Race(ApproveJoinRequest(seeded.RequestId, new MeetBeforeAppointmentSave(alone)));

        var (credits, joined, status) = ReadJoin(seeded);

        Assert.True(IsAlreadyChanged(errors[0]), Describe(errors));
        Assert.Equal((4, 0, BusinessStatuses.Declined), (credits, joined, status));
    }

    /// <summary>When taking the credit fails, the client is not joined and the request stays pending.</summary>
    [SqlServerFact]
    public async Task Failing_credit_charge_on_join_leaves_the_client_out_and_the_request_pending()
    {
        await WarmUp();
        var seeded = SeedJoin(credits: 4);
        var (failingClientService, recorder) = RecordingProxy<IClientService>.Create();
        recorder.Throw = new InvalidOperationException("Credits not saved (test).");
        using var alone = new Barrier(1);

        var errors = await Race(Join(seeded.RequestId, new MeetBeforeAppointmentSave(alone), failingClientService));

        var (credits, joined, status) = ReadJoin(seeded);

        Assert.NotNull(errors[0]);
        Assert.Equal((4, 0, BusinessStatuses.Pending), (credits, joined, status));
    }

    /// <summary>
    /// One client's two appointments approved at once: each has its own appointment lock, but both
    /// take a credit from the same client. Both credits are taken. Before, each counted from the
    /// credits it had loaded (5 - 1 = 4 twice), so one credit was lost, or the second save failed.
    /// </summary>
    [SqlServerFact]
    public async Task Two_appointments_of_one_client_approved_at_once_take_both_credits()
    {
        await WarmUp();
        var seeded = SeedTwoAppointmentsOfOneClient(credits: 5);
        using var barrier = new Barrier(2);

        var errors = await Race(
            Approve(seeded.First, new MeetBeforeAppointmentSave(barrier), new StrongBox<int>()),
            Approve(seeded.Second, new MeetBeforeAppointmentSave(barrier), new StrongBox<int>()));

        var (credits, first, second) = ReadTwo(seeded);

        Assert.True(credits == 3 && first == BusinessStatuses.Approved && second == BusinessStatuses.Approved,
            $"credits {credits}, appointments {first} and {second}; expected 3 credits and both Approved. " +
            $"Sides: {Describe(errors)}");
        Assert.All(errors, Assert.Null);
    }

    /// <summary>
    /// The client's last credit asked for by two approvals at once: one gets it, the other is refused
    /// and its appointment stays pending. Credits never go below zero.
    /// </summary>
    [SqlServerFact]
    public async Task Last_credit_asked_for_twice_at_once_is_taken_once_and_never_below_zero()
    {
        await WarmUp();
        var seeded = SeedTwoAppointmentsOfOneClient(credits: 1);
        using var barrier = new Barrier(2);

        var errors = await Race(
            Approve(seeded.First, new MeetBeforeAppointmentSave(barrier), new StrongBox<int>()),
            Approve(seeded.Second, new MeetBeforeAppointmentSave(barrier), new StrongBox<int>()));

        var (credits, first, second) = ReadTwo(seeded);

        Assert.True(credits == 0, $"credits {credits}, appointments {first} and {second}. Sides: {Describe(errors)}");
        Assert.Single(errors, e => e is null);
        Assert.Single(errors, IsNotEnoughCredits);
        Assert.Equal(new[] { BusinessStatuses.Approved, BusinessStatuses.Pending }.Order(), new[] { first, second }.Order());
    }

    [SqlServerFact]
    public async Task Approving_for_a_client_without_credits_is_refused_and_changes_nothing()
    {
        await WarmUp();
        var seeded = Seed(credits: 0, BusinessStatuses.Pending);
        using var alone = new Barrier(1);

        var errors = await Race(Approve(seeded.AppointmentId, new MeetBeforeAppointmentSave(alone), new StrongBox<int>()));

        var (credits, status, _) = Read(seeded);

        Assert.True(IsNotEnoughCredits(errors[0]), Describe(errors));
        Assert.Equal(0, credits);
        Assert.Equal(BusinessStatuses.Pending, status);
    }
}

using System.Text;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Features.Trainings;
using ApexPerformance.API.Services.Interfaces;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.Tests;

/// <summary>
/// A coach logged in as a client imports their own trainings from Excel or CSV (Numbers exports to those).
/// </summary>
public class TrainingImportTests
{
    private static readonly Guid Squat = Guid.NewGuid();
    private static readonly Guid Plank = Guid.NewGuid();
    private static readonly Guid Running = Guid.NewGuid();

    private static readonly Dictionary<string, Guid> Workouts = new()
    {
        ["cucanj"] = Squat, ["squat"] = Squat, ["plank"] = Plank, ["trcanje"] = Running
    };

    private static readonly DateOnly Today = new(2026, 12, 21);

    private static readonly Client Me = new()
    {
        Id = Guid.NewGuid(), FirstName = "Ivo", LastName = "Ivić", Email = "ivo@example.com", Phone = "1"
    };

    private static DateTimeOffset At(DateOnly date, TimeOnly time) => new(date.ToDateTime(time), TimeSpan.FromHours(1));

    private static List<TrainingImportRow> Csv(string text)
        => TrainingImportFile.Load(new MemoryStream(Encoding.UTF8.GetBytes(text)), "treninzi.csv");

    private static TrainingImportPlan.Result Plan(List<TrainingImportRow> rows, HashSet<string>? existing = null)
        => TrainingImportPlan.Build(rows, Workouts, existing ?? [], Me, Today, At);

    [Fact]
    public void Rows_become_trainings_exercises_and_sets()
    {
        var rows = Csv("""
            Datum;Vrijeme;Trening;Vježba;Ponavljanja;Težina (kg);Trajanje (s ili min:s);Udaljenost (km);Napomena
            20.12.2026.;18:00;Snaga – noge;Čučanj;8;80;;;Zagrijavanje
            20.12.2026.;18:00;Snaga – noge;čučanj;8;85,5;;;
            20.12.2026.;18:00;Snaga – noge;Plank;;;1:30;;
            23.12.2026.;07:00;Trčanje;Trčanje;;;45:00;8,5;
            """);

        var plan = Plan(rows);

        Assert.Empty(plan.Issues);
        Assert.Equal(2, plan.Trainings.Count);

        var legs = plan.Trainings[0];
        Assert.Equal("Snaga – noge", legs.Name);
        Assert.Equal(At(new DateOnly(2026, 12, 20), new TimeOnly(18, 0)), legs.Date);
        Assert.True(legs.IsCompleted);
        Assert.Equal(legs.Date, legs.CompletedAt);
        Assert.Equal(Me.Id, legs.ClientId);

        var exercises = legs.Exercises.ToList();
        Assert.Equal(new[] { Squat, Plank }, exercises.Select(x => x.WorkoutId));
        Assert.Equal("Zagrijavanje", exercises[0].Note);
        Assert.Equal(new decimal?[] { 80, 85.5m }, exercises[0].Sets.Select(x => x.Weight));
        Assert.Equal(new[] { "8", "8" }, exercises[0].Sets.Select(x => x.Reps));
        Assert.Equal(90, exercises[1].Sets.Single().DurationSeconds);

        var run = plan.Trainings[1];
        Assert.False(run.IsCompleted);
        Assert.Null(run.CompletedAt);
        var set = run.Exercises.Single().Sets.Single();
        Assert.Equal(45 * 60, set.DurationSeconds);
        Assert.Equal(8500, set.DistanceMeters);
    }

    [Fact]
    public void Same_exercise_again_after_another_one_is_a_new_exercise()
    {
        var plan = Plan(Csv("""
            Datum,Trening,Vježba,Ponavljanja
            1.12.2026,A,Čučanj,5
            1.12.2026,A,Plank,
            1.12.2026,A,Čučanj,5
            """));

        Assert.Equal(new[] { Squat, Plank, Squat }, plan.Trainings.Single().Exercises.Select(x => x.WorkoutId));
        Assert.Empty(plan.Trainings.Single().Exercises.ElementAt(1).Sets);
    }

    [Fact]
    public void Training_without_time_is_at_midday()
    {
        var training = Plan(Csv("Date,Training,Exercise\n2026-12-01,A,Squat")).Trainings.Single();
        Assert.Equal(At(new DateOnly(2026, 12, 1), new TimeOnly(12, 0)), training.Date);
    }

    [Fact]
    public void Training_with_a_bad_row_is_left_out_whole_and_the_rows_are_said()
    {
        var plan = Plan(Csv("""
            Datum;Trening;Vježba;Težina
            1.12.2026.;A;Čučanj;80
            1.12.2026.;A;Mrtvo dizanje;100
            1.12.2026.;A;Plank;teško
            2.12.2026.;B;Plank;
            """));

        Assert.Equal("B", plan.Trainings.Single().Name);
        Assert.Equal(1, plan.SkippedCount);
        Assert.Equal(new[] { 3, 4 }, plan.Issues.Select(x => x.RowNumber));
        Assert.Contains("katalogu", plan.Issues[0].Reason);
        Assert.Contains("Težina", plan.Issues[1].Reason);
    }

    [Fact]
    public void Rows_without_date_or_training_are_reported()
    {
        var plan = Plan(Csv("Datum;Trening;Vježba\n;A;Plank\n32.12.2026.;A;Plank\n1.12.2026.;;Plank"));

        Assert.Empty(plan.Trainings);
        Assert.Equal(new[] { 2, 3, 4 }, plan.Issues.Select(x => x.RowNumber));
        Assert.Contains("Nedostaje datum", plan.Issues[0].Reason);
        Assert.Contains("Datum nije ispravan", plan.Issues[1].Reason);
        Assert.Contains("Nedostaje naziv treninga", plan.Issues[2].Reason);
    }

    [Fact]
    public void Training_already_saved_or_twice_in_the_file_is_imported_once()
    {
        var rows = Csv("Datum;Vrijeme;Trening;Vježba\n1.12.2026.;8:00;Snaga;Plank\n1.12.2026.;19:00;snaga;Plank\n2.12.2026.;;Trčanje;Trčanje");
        var existing = new HashSet<string> { TrainingImportPlan.Key(new DateOnly(2026, 12, 2), " TRČANJE ") };

        var plan = Plan(rows, existing);

        Assert.Equal("Snaga", plan.Trainings.Single().Name);
        Assert.Equal(2, plan.SkippedCount);
        Assert.All(plan.Issues, x => Assert.Contains("već postoji", x.Reason));
    }

    [Fact]
    public void Missing_required_column_is_said_by_name()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Csv("Datum;Vježba\n1.12.2026.;Plank"));
        Assert.Contains("Trening", error.Message);
    }

    [Fact]
    public void Csv_quotes_windows_1250_and_comma_separator_are_read()
    {
        var text = "Datum,Trening,Vježba,Napomena\r\n1.12.2026,\"Snaga, gornji dio\",Čučanj,\"rekao \"\"lagano\"\"\r\nsljedeći put\"\r\n";
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var rows = TrainingImportFile.Load(new MemoryStream(Encoding.GetEncoding(1250).GetBytes(text)), "a.CSV");

        var row = rows.Single();
        Assert.Equal("Snaga, gornji dio", row.Training);
        Assert.Equal("Čučanj", row.Exercise);
        Assert.Equal("rekao \"lagano\"\r\nsljedeći put", row.Note);
        Assert.Equal(2, row.RowNumber);
    }

    [Fact]
    public void Excel_dates_times_and_numbers_are_read_typed()
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("List");
        sheet.Cell(2, 2).Value = "Trening";
        sheet.Cell(2, 3).Value = "Datum";
        sheet.Cell(2, 4).Value = "Vrijeme";
        sheet.Cell(2, 5).Value = "Vježba";
        sheet.Cell(2, 6).Value = "Težina (kg)";
        sheet.Cell(2, 7).Value = "Trajanje";
        sheet.Cell(3, 2).Value = "Noge";
        sheet.Cell(3, 3).Value = new DateTime(2026, 12, 5);
        sheet.Cell(3, 4).Value = TimeSpan.FromHours(17.5);
        sheet.Cell(3, 5).Value = "Plank";
        sheet.Cell(3, 6).Value = 12.5;
        sheet.Cell(3, 7).Value = TimeSpan.FromSeconds(75);
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;

        var row = TrainingImportFile.Load(stream, "t.xlsx").Single();

        Assert.Null(row.Error);
        Assert.Equal(new DateOnly(2026, 12, 5), row.Date);
        Assert.Equal(new TimeOnly(17, 30), row.Time);
        Assert.Equal(12.5m, row.Weight);
        Assert.Equal(75, row.DurationSeconds);
        Assert.Equal(3, row.RowNumber);
    }

    [Fact]
    public void Template_reads_back_as_valid_rows_with_the_exercises_listed()
    {
        var bytes = TrainingImportFile.Template(["Čučanj", "Plank", "Trčanje", "plank"]);
        var rows = TrainingImportFile.Load(new MemoryStream(bytes), "Apex_predlozak_treninzi.xlsx");

        Assert.Equal(4, rows.Count);
        Assert.All(rows, x => Assert.Null(x.Error));
        Assert.Equal(2, Plan(rows).Trainings.Count);

        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        // Header and three names: "plank" is the same exercise as "Plank".
        Assert.Equal(4, workbook.Worksheet("Vježbe").LastRowUsed()!.RowNumber());
    }

    [Theory]
    [InlineData("21.12.2026.", 2026, 12, 21)]
    [InlineData("21. 12. 2026.", 2026, 12, 21)]
    [InlineData("1.2.26", 2026, 2, 1)]
    [InlineData("2026-12-21", 2026, 12, 21)]
    [InlineData("21/12/2026", 2026, 12, 21)]
    [InlineData("21.12.2026. 18:30", 2026, 12, 21)]
    public void Dates_in_common_formats(string text, int year, int month, int day)
        => Assert.Equal(new DateOnly(year, month, day), TrainingImportFile.ParseDate(text, out _));

    [Theory]
    [InlineData("90", 90)]
    [InlineData("1:30", 90)]
    [InlineData("1:05:00", 3900)]
    public void Durations(string text, int seconds) => Assert.Equal(seconds, TrainingImportFile.ParseDuration(text, out _));

    [Theory]
    [InlineData("xlsx.csv", true)]
    [InlineData("a.XLSX", true)]
    [InlineData("a.numbers", false)]
    [InlineData("a.xls", false)]
    public void Supported_files(string name, bool supported) => Assert.Equal(supported, TrainingImportFile.IsSupported(name));

    private sealed class FakeUser(Guid userId, params string[] roles) : ICurrentUserService
    {
        public Guid UserId { get; } = userId;
        public bool LoggedUserHasRole(string requiredRole) => roles.Contains(requiredRole);
    }

    [Fact]
    public async Task Coach_in_own_client_profile_sees_planned_trainings_other_clients_do_not()
    {
        var coachUser = Guid.NewGuid();
        var clientUser = Guid.NewGuid();
        var options = new DbContextOptionsBuilder<ApexPerformanceContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

        await using (var seed = new ApexPerformanceContext(options, new FakeUser(coachUser)))
        {
            seed.Coaches.Add(new Coach { UserId = coachUser, FirstName = "T", LastName = "R", Email = "t@x", Phone = "1" });

            foreach (var userId in new[] { coachUser, clientUser })
            {
                var client = new Client { UserId = userId, FirstName = "K", LastName = "L", Email = "k@x", Phone = "1" };
                seed.Clients.Add(client);
                seed.Trainings.Add(new Training { Name = "Planiran", Date = DateTimeOffset.UtcNow.AddDays(3), Client = client });
                seed.Trainings.Add(new Training { Name = "Odrađen", Date = DateTimeOffset.UtcNow, IsCompleted = true, Client = client });
            }

            await seed.SaveChangesAsync();
        }

        async Task<List<string>> Visible(Guid userId, params string[] roles)
        {
            var user = new FakeUser(userId, roles);
            await using var context = new ApexPerformanceContext(options, user);
            return await (await TrainingAccess.GetVisibleTrainings(context, user, default))
                .OrderBy(x => x.Name).Select(x => x.Name).ToListAsync();
        }

        Assert.Equal(new[] { "Odrađen", "Planiran" }, await Visible(coachUser, UserRoles.Client));
        Assert.Equal(new[] { "Odrađen" }, await Visible(clientUser, UserRoles.Client));

        await using var check = new ApexPerformanceContext(options, new FakeUser(clientUser));
        Assert.False(await TrainingAccess.IsCoachInOwnClientProfile(check, new FakeUser(clientUser, UserRoles.Client), default));
        Assert.True(await TrainingAccess.IsCoachInOwnClientProfile(check, new FakeUser(coachUser, UserRoles.Client), default));
        Assert.False(await TrainingAccess.IsCoachInOwnClientProfile(check,
            new FakeUser(coachUser, UserRoles.Client, UserRoles.Coach), default));
    }
}

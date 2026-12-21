using System.Globalization;
using System.Text;
using ApexPerformance.API.Database.Entities;
using ClosedXML.Excel;

namespace ApexPerformance.API.Features.Trainings;

/// <summary>
/// One row of an imported trainings file: one set of one exercise. Rows with the same date, time and
/// training name make one training; consecutive rows with the same exercise make its sets.
/// </summary>
public sealed record TrainingImportRow(
    int RowNumber,
    DateOnly? Date,
    TimeOnly? Time,
    string Training,
    string Exercise,
    string? Reps,
    decimal? Weight,
    int? DurationSeconds,
    int? DistanceMeters,
    string? Note,
    string? Error = null);

/// <summary>A row (or a whole training) that was not imported, and why.</summary>
public sealed record TrainingImportIssue(int RowNumber, string Training, string Exercise, string Reason);

public sealed record TrainingImportResponse(
    int CreatedTrainingsCount,
    int SkippedTrainingsCount,
    List<TrainingImportIssue> Issues);

/// <summary>
/// Reads the trainings file. Excel (.xlsx) and CSV are supported; Numbers files are exported from
/// Numbers to one of those (Share → Export → Excel or CSV), its own format can't be read reliably.
/// The first sheet's first used row is the header; columns are found by name (Croatian or English,
/// letter case, diacritics and a unit in brackets don't matter) so they can be in any order.
/// </summary>
public static class TrainingImportFile
{
    public const int MaxRows = 5000;

    public static readonly string[] Extensions = [".xlsx", ".csv"];

    // Column → accepted header names, normalized (see NormalizeHeader).
    private static readonly Dictionary<string, string[]> Columns = new()
    {
        ["date"] = ["datum", "date"],
        ["time"] = ["vrijeme", "time"],
        ["training"] = ["trening", "training", "naziv treninga"],
        ["exercise"] = ["vjezba", "exercise", "workout"],
        ["reps"] = ["ponavljanja", "reps", "repetitions"],
        ["weight"] = ["tezina", "weight"],
        ["duration"] = ["trajanje", "duration"],
        ["distance"] = ["udaljenost", "distance"],
        ["note"] = ["napomena", "note", "notes"]
    };

    private static readonly string[] Required = ["date", "training", "exercise"];

    /// <summary>Header row of the template, in the order of the template's columns.</summary>
    public static readonly string[] TemplateHeaders =
        ["Datum", "Vrijeme", "Trening", "Vježba", "Ponavljanja", "Težina (kg)", "Trajanje (s ili min:s)",
            "Udaljenost (km)", "Napomena"];

    public static bool IsSupported(string? fileName)
        => fileName is not null && Extensions.Any(x => fileName.EndsWith(x, StringComparison.OrdinalIgnoreCase));

    /// <exception cref="InvalidOperationException">The file can't be read or a required column is missing.</exception>
    public static List<TrainingImportRow> Load(Stream stream, string fileName)
        => fileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ? LoadCsv(stream) : LoadExcel(stream);

    private static List<TrainingImportRow> LoadExcel(Stream stream)
    {
        var seekable = new MemoryStream();
        stream.CopyTo(seekable);
        seekable.Position = 0;

        using var workbook = new XLWorkbook(seekable);
        var sheet = workbook.Worksheets.First();
        var header = sheet.FirstRowUsed() ?? throw new InvalidOperationException("Datoteka je prazna.");
        var lastColumn = header.LastCellUsed()?.Address.ColumnNumber ?? 0;
        var columns = MapColumns(Enumerable.Range(1, lastColumn)
            .Select(i => header.Cell(i).GetFormattedString()).ToList());

        var rows = new List<TrainingImportRow>();
        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 0;

        for (var number = header.RowNumber() + 1; number <= lastRow; number++)
        {
            var row = sheet.Row(number);

            if (row.IsEmpty()) continue;

            IXLCell? Cell(string column) => columns.TryGetValue(column, out var index) ? row.Cell(index + 1) : null;

            rows.Add(Parse(number, column => Cell(column) is { } cell ? new CellValue(cell) : null));

            if (rows.Count > MaxRows)
                throw new InvalidOperationException($"Datoteka ima više od {MaxRows} redaka.");
        }

        return rows;
    }

    private static List<TrainingImportRow> LoadCsv(Stream stream)
    {
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        var text = Decode(memory.ToArray());
        var lines = CsvLines(text);
        var headerIndex = lines.FindIndex(x => x.fields.Any(f => !string.IsNullOrWhiteSpace(f)));

        if (headerIndex < 0)
            throw new InvalidOperationException("Datoteka je prazna.");

        var columns = MapColumns(lines[headerIndex].fields);
        var rows = new List<TrainingImportRow>();

        foreach (var (number, fields) in lines.Skip(headerIndex + 1))
        {
            if (fields.All(string.IsNullOrWhiteSpace)) continue;

            rows.Add(Parse(number, column =>
                columns.TryGetValue(column, out var index) && index < fields.Count
                    ? new CellValue(fields[index])
                    : null));

            if (rows.Count > MaxRows)
                throw new InvalidOperationException($"Datoteka ima više od {MaxRows} redaka.");
        }

        return rows;
    }

    /// <summary>UTF-8 (Numbers, Google Sheets, Excel "CSV UTF-8"); otherwise Windows-1250 (Excel's plain CSV on Croatian Windows).</summary>
    private static string Decode(byte[] bytes)
    {
        try
        {
            return new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1250).GetString(bytes);
        }
    }

    /// <summary>Splits CSV text into rows (with their 1-based line numbers) and fields; the separator is
    /// whichever of ; , or tab the header line has most of. Quoted fields may contain separators,
    /// doubled quotes and line breaks.</summary>
    internal static List<(int number, List<string> fields)> CsvLines(string text)
    {
        var firstLine = text.Split('\n')[0];
        var separator = new[] { ';', ',', '\t' }.OrderByDescending(c => firstLine.Count(x => x == c)).First();

        var result = new List<(int, List<string>)>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var line = 1;
        var rowStart = 1;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];

            if (inQuotes)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else if (c == '"') inQuotes = false;
                else
                {
                    if (c == '\n') line++;
                    field.Append(c);
                }
            }
            else if (c == '"') inQuotes = true;
            else if (c == separator)
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                fields.Add(field.ToString());
                field.Clear();
                result.Add((rowStart, fields));
                fields = [];
                line++;
                rowStart = line;
            }
            else field.Append(c);
        }

        if (field.Length > 0 || fields.Count > 0)
        {
            fields.Add(field.ToString());
            result.Add((rowStart, fields));
        }

        return result;
    }

    private static Dictionary<string, int> MapColumns(IReadOnlyList<string> headers)
    {
        var columns = new Dictionary<string, int>();

        for (var i = 0; i < headers.Count; i++)
        {
            var name = NormalizeHeader(headers[i]);
            var column = Columns.FirstOrDefault(x => x.Value.Contains(name)).Key;

            if (column is not null && !columns.ContainsKey(column))
                columns[column] = i;
        }

        var missing = Required.Where(x => !columns.ContainsKey(x)).ToList();

        if (missing.Count > 0)
            throw new InvalidOperationException("Nedostaju stupci: " + string.Join(", ",
                missing.Select(x => TemplateHeaders[Array.IndexOf(Columns.Keys.ToArray(), x)])) + ".");

        return columns;
    }

    internal static string NormalizeHeader(string? header)
    {
        var text = (header ?? "").Split('(')[0].Trim().ToLowerInvariant();
        return RemoveDiacritics(text);
    }

    internal static string RemoveDiacritics(string text)
        => new(text.Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());

    /// <summary>A cell's value from Excel (keeps dates, times and numbers typed) or CSV (text).</summary>
    private sealed class CellValue
    {
        private readonly IXLCell? _cell;
        private readonly string? _text;

        public CellValue(IXLCell cell) => _cell = cell;
        public CellValue(string text) => _text = text;

        public string Text => (_cell?.GetFormattedString() ?? _text ?? "").Trim();

        public DateOnly? Date(out bool invalid)
        {
            invalid = false;

            if (_cell is { DataType: XLDataType.DateTime })
                return DateOnly.FromDateTime(_cell.GetDateTime());

            if (_cell is { DataType: XLDataType.Number })
            {
                var number = _cell.GetDouble();
                if (number is > 0 and < 2958466) return DateOnly.FromDateTime(DateTime.FromOADate(number));
            }

            return ParseDate(Text, out invalid);
        }

        public TimeOnly? Time(out bool invalid)
        {
            invalid = false;

            if (_cell is { DataType: XLDataType.TimeSpan })
                return TimeOnly.FromTimeSpan(_cell.GetTimeSpan());

            if (_cell is { DataType: XLDataType.DateTime })
                return TimeOnly.FromDateTime(_cell.GetDateTime());

            if (_cell is { DataType: XLDataType.Number } && _cell.GetDouble() is >= 0 and < 1 and var fraction)
                return TimeOnly.FromTimeSpan(TimeSpan.FromDays(fraction));

            return ParseTime(Text, out invalid);
        }

        /// <summary>Duration typed as an Excel time (0:01:30) counts as minutes and seconds.</summary>
        public int? Duration(out bool invalid)
        {
            invalid = false;

            if (_cell is { DataType: XLDataType.TimeSpan })
                return (int)Math.Round(_cell.GetTimeSpan().TotalSeconds);

            return ParseDuration(Text, out invalid);
        }
    }

    private static TrainingImportRow Parse(int number, Func<string, CellValue?> cell)
    {
        string Text(string column) => cell(column)?.Text ?? "";
        string? Optional(string column) => Text(column) is { Length: > 0 } value ? value : null;

        var errors = new List<string>();
        var training = Text("training");
        var exercise = Text("exercise");

        var badDate = false;
        var date = cell("date") is { } dateCell ? dateCell.Date(out badDate) : null;
        if (date is null) errors.Add(badDate ? "Datum nije ispravan (npr. 21.12.2026.)." : "Nedostaje datum.");

        var badTime = false;
        var time = cell("time") is { } timeCell ? timeCell.Time(out badTime) : null;
        if (badTime) errors.Add("Vrijeme nije ispravno (npr. 18:30).");

        if (training.Length == 0) errors.Add("Nedostaje naziv treninga.");
        else if (training.Length > 200) errors.Add("Naziv treninga je dulji od 200 znakova.");

        if (exercise.Length == 0) errors.Add("Nedostaje vježba.");

        var reps = Optional("reps");
        if (reps is { Length: > 50 }) errors.Add("Ponavljanja su dulja od 50 znakova.");

        var weight = ParseDecimal(Optional("weight"), out var badWeight);
        if (badWeight || weight is < 0 or > 10000) errors.Add("Težina nije ispravna (kilogrami, npr. 62,5).");

        var badDuration = false;
        var duration = cell("duration") is { } durationCell ? durationCell.Duration(out badDuration) : null;
        if (badDuration || duration is < 0) errors.Add("Trajanje nije ispravno (sekunde ili min:s, npr. 90 ili 1:30).");

        var distance = ParseDecimal(Optional("distance"), out var badDistance);
        if (badDistance || distance is < 0 or > 1000) errors.Add("Udaljenost nije ispravna (kilometri, npr. 5,2).");

        var note = Optional("note");
        if (note is { Length: > 500 }) errors.Add("Napomena je dulja od 500 znakova.");

        return new TrainingImportRow(number, date, time, training, exercise, reps, weight, duration,
            distance is null ? null : (int)Math.Round(distance.Value * 1000), note,
            errors.Count == 0 ? null : string.Join(" ", errors));
    }

    private static readonly string[] DateFormats =
        ["d.M.yyyy.", "d.M.yyyy", "d. M. yyyy.", "d. M. yyyy", "d.M.yy.", "d.M.yy", "yyyy-MM-dd", "d/M/yyyy", "d/M/yy", "d-M-yyyy"];

    internal static DateOnly? ParseDate(string text, out bool invalid)
    {
        invalid = false;
        if (text.Length == 0) return null;

        // A date with a time (e.g. "21.12.2026. 18:30" from a CSV) keeps only the date.
        var datePart = text.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 1 } parts &&
                       parts[^1].Contains(':')
            ? string.Join(' ', parts[..^1])
            : text;

        if (DateOnly.TryParseExact(datePart, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None,
                out var date))
            return date;

        invalid = true;
        return null;
    }

    internal static TimeOnly? ParseTime(string text, out bool invalid)
    {
        invalid = false;
        if (text.Length == 0) return null;

        if (TimeOnly.TryParseExact(text.Replace('.', ':'), ["H:mm", "H:mm:ss"], CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var time))
            return time;

        invalid = true;
        return null;
    }

    /// <summary>Seconds ("90"), minutes and seconds ("1:30") or hours, minutes and seconds ("1:05:00").</summary>
    internal static int? ParseDuration(string text, out bool invalid)
    {
        invalid = false;
        if (text.Length == 0) return null;

        var parts = text.Split(':');

        if (parts.Length is >= 1 and <= 3 && parts.All(x => int.TryParse(x.Trim(), NumberStyles.None,
                CultureInfo.InvariantCulture, out _)))
        {
            var seconds = parts.Aggregate(0, (total, part) => total * 60 + int.Parse(part.Trim(), CultureInfo.InvariantCulture));
            if (seconds <= 24 * 3600) return seconds;
        }

        invalid = true;
        return null;
    }

    /// <summary>Decimal comma or point; a thousands separator isn't expected in these values.</summary>
    internal static decimal? ParseDecimal(string? text, out bool invalid)
    {
        invalid = false;
        if (string.IsNullOrWhiteSpace(text)) return null;

        var cleaned = text.Trim().Replace(" ", "").Replace(',', '.');

        foreach (var unit in new[] { "kg", "km" })
            if (cleaned.EndsWith(unit, StringComparison.OrdinalIgnoreCase))
                cleaned = cleaned[..^unit.Length];

        if (decimal.TryParse(cleaned, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out var value))
            return value;

        invalid = true;
        return null;
    }

    /// <summary>The template: header, three example rows and a sheet with the exercise names to copy.</summary>
    public static byte[] Template(IEnumerable<string> exerciseNames)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Treninzi");

        for (var i = 0; i < TemplateHeaders.Length; i++)
            sheet.Cell(1, i + 1).Value = TemplateHeaders[i];

        sheet.Row(1).Style.Font.Bold = true;

        var day = new DateTime(2026, 12, 21);
        object?[][] examples =
        [
            [day, "18:00", "Snaga – noge", "Čučanj", "8", 80, null, null, "Zagrijavanje 2 serije"],
            [day, "18:00", "Snaga – noge", "Čučanj", "8", 85, null, null, null],
            [day, "18:00", "Snaga – noge", "Plank", null, null, "1:30", null, null],
            [day.AddDays(2), "07:00", "Trčanje", "Trčanje", null, null, "45:00", 8.5, null]
        ];

        for (var r = 0; r < examples.Length; r++)
        for (var c = 0; c < examples[r].Length; c++)
        {
            var cell = sheet.Cell(r + 2, c + 1);

            switch (examples[r][c])
            {
                case DateTime date:
                    cell.Value = date;
                    cell.Style.DateFormat.Format = "d.m.yyyy.";
                    break;
                case int number: cell.Value = number; break;
                case double number: cell.Value = number; break;
                case string text: cell.Value = text; cell.Style.NumberFormat.Format = "@"; break;
            }
        }

        sheet.Columns().AdjustToContents();

        var help = workbook.AddWorksheet("Upute");
        string[] lines =
        [
            "Jedan redak je jedna serija jedne vježbe.",
            "Redci s istim datumom, vremenom i nazivom treninga čine jedan trening.",
            "Uzastopni redci s istom vježbom su njezine serije.",
            "Vježba mora postojati u katalogu vježbi (popis je na listu Vježbe); naziv se piše isto.",
            "Obavezni su Datum, Trening i Vježba; ostali stupci su po potrebi.",
            "Trajanje: sekunde (90) ili minute:sekunde (1:30). Udaljenost u kilometrima, težina u kilogramima.",
            "Treninzi prije današnjeg dana uvoze se kao odrađeni, kasniji kao planirani.",
            "Trening s istim nazivom na isti dan se ne uvozi ponovno.",
            "Numbers: Dijeli → Izvezi → Excel ili CSV, pa uvezite tu datoteku."
        ];

        for (var i = 0; i < lines.Length; i++)
            help.Cell(i + 1, 1).Value = lines[i];

        help.Column(1).AdjustToContents();

        var exercises = workbook.AddWorksheet("Vježbe");
        exercises.Cell(1, 1).Value = "Vježba";
        exercises.Row(1).Style.Font.Bold = true;
        var row = 2;

        foreach (var name in exerciseNames.Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(x => x, StringComparer.Create(new CultureInfo("hr-HR"), true)))
            exercises.Cell(row++, 1).Value = name;

        exercises.Column(1).AdjustToContents();

        using var output = new MemoryStream();
        workbook.SaveAs(output);
        return output.ToArray();
    }
}

/// <summary>
/// Turns parsed rows into trainings: groups them, finds the exercises in the catalog and leaves out
/// trainings that are already there. A training with any bad row is left out whole, so nothing is
/// imported half; the issues say which rows to fix.
/// </summary>
public static class TrainingImportPlan
{
    public sealed record Result(List<Training> Trainings, int SkippedCount, List<TrainingImportIssue> Issues);

    /// <summary>Time of a training whose row has no time: midday, so it stays on its day in any time zone.</summary>
    public static readonly TimeOnly DefaultTime = new(12, 0);

    public static string Key(DateOnly date, string trainingName)
        => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "\u001f" + NormalizeName(trainingName);

    public static string NormalizeName(string? name)
        => TrainingImportFile.RemoveDiacritics(string.Join(' ',
            (name ?? "").ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));

    /// <param name="workouts">Exercise name (normalized, any language) → workout id.</param>
    /// <param name="existing">Keys (<see cref="Key"/>) of the client's trainings already saved.</param>
    /// <param name="toInstant">Local date and time → instant (the club's time zone).</param>
    public static Result Build(IReadOnlyList<TrainingImportRow> rows, IReadOnlyDictionary<string, Guid> workouts,
        IReadOnlySet<string> existing, Client client, DateOnly today, Func<DateOnly, TimeOnly, DateTimeOffset> toInstant)
    {
        var issues = new List<TrainingImportIssue>();
        var trainings = new List<Training>();
        var skipped = 0;
        var seen = new HashSet<string>();

        var groups = rows
            .Where(x => x.Date is not null && x.Training.Length > 0)
            .GroupBy(x => (Date: x.Date!.Value, Time: x.Time ?? DefaultTime, Name: NormalizeName(x.Training)));

        // Rows that can't even be placed in a training.
        foreach (var row in rows.Where(x => x.Date is null || x.Training.Length == 0))
            issues.Add(new TrainingImportIssue(row.RowNumber, row.Training, row.Exercise, row.Error ?? "Redak nije ispravan."));

        foreach (var group in groups.OrderBy(x => x.Key.Date).ThenBy(x => x.Key.Time))
        {
            var groupRows = group.OrderBy(x => x.RowNumber).ToList();
            var name = groupRows[0].Training;
            var key = Key(group.Key.Date, name);

            if (existing.Contains(key) || !seen.Add(key))
            {
                skipped++;
                issues.Add(new TrainingImportIssue(groupRows[0].RowNumber, name, "",
                    "Trening s istim nazivom na taj dan već postoji, nije uvezen ponovno."));
                continue;
            }

            var rowIssues = new List<TrainingImportIssue>();

            foreach (var row in groupRows)
            {
                if (row.Error is not null)
                    rowIssues.Add(new TrainingImportIssue(row.RowNumber, name, row.Exercise, row.Error));
                else if (!workouts.ContainsKey(NormalizeName(row.Exercise)))
                    rowIssues.Add(new TrainingImportIssue(row.RowNumber, name, row.Exercise,
                        "Vježba ne postoji u katalogu vježbi; dodajte je ili ispravite naziv."));
            }

            if (rowIssues.Count > 0)
            {
                skipped++;
                issues.AddRange(rowIssues);
                continue;
            }

            var date = toInstant(group.Key.Date, group.Key.Time);
            var isCompleted = group.Key.Date < today;
            var training = new Training
            {
                Name = name.Trim(),
                Date = date,
                IsCompleted = isCompleted,
                CompletedAt = isCompleted ? date : null,
                Client = client,
                ClientId = client.Id
            };

            TrainingExercise? current = null;

            foreach (var row in groupRows)
            {
                var workoutId = workouts[NormalizeName(row.Exercise)];

                if (current is null || current.WorkoutId != workoutId)
                {
                    current = new TrainingExercise { WorkoutId = workoutId, Order = training.Exercises.Count };
                    training.Exercises.Add(current);
                }

                if (row.Note is not null && current.Note is null)
                    current.Note = row.Note;

                if (row.Reps is null && row.Weight is null && row.DurationSeconds is null && row.DistanceMeters is null)
                    continue;

                current.Sets.Add(new TrainingExerciseSet
                {
                    Order = current.Sets.Count,
                    Reps = row.Reps,
                    Weight = row.Weight,
                    DurationSeconds = row.DurationSeconds,
                    DistanceMeters = row.DistanceMeters
                });
            }

            trainings.Add(training);
        }

        return new Result(trainings, skipped, issues.OrderBy(x => x.RowNumber).ToList());
    }
}

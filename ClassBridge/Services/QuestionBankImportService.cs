using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using System.Text;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public sealed class QuestionBankImportService
{
    private const int MaxRows = 500;
    private const string ExamplePrefix = "[EXAMPLE]";

    private static readonly Dictionary<string, QuestionType> TypeNames = new()
    {
        ["singlechoice"] = QuestionType.SingleChoice,
        ["single"] = QuestionType.SingleChoice,
        ["mcq"] = QuestionType.SingleChoice,
        ["1"] = QuestionType.SingleChoice,
        ["multiplechoice"] = QuestionType.MultipleChoice,
        ["multiple"] = QuestionType.MultipleChoice,
        ["multi"] = QuestionType.MultipleChoice,
        ["2"] = QuestionType.MultipleChoice,
        ["truefalse"] = QuestionType.TrueFalse,
        ["tf"] = QuestionType.TrueFalse,
        ["3"] = QuestionType.TrueFalse,
        ["fillblank"] = QuestionType.FillBlank,
        ["fillintheblank"] = QuestionType.FillBlank,
        ["fill"] = QuestionType.FillBlank,
        ["4"] = QuestionType.FillBlank,
        ["matching"] = QuestionType.Matching,
        ["match"] = QuestionType.Matching,
        ["5"] = QuestionType.Matching,
        ["ordering"] = QuestionType.Ordering,
        ["order"] = QuestionType.Ordering,
        ["6"] = QuestionType.Ordering,
        ["written"] = QuestionType.Written,
        ["essay"] = QuestionType.Written,
        ["7"] = QuestionType.Written
    };

    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;
    private readonly QuestionBankService _bankService;

    public QuestionBankImportService(
        IDbContextFactory<ApplicationDbContext> contextFactory,
        QuestionBankService bankService)
    {
        _contextFactory = contextFactory;
        _bankService = bankService;
    }

    public static byte[] BuildTemplate()
    {
        var header = new[]
        {
            "Type", "Question", "Points", "Correct", "ModelAnswer",
            "Option1", "Option2", "Option3", "Option4", "Option5",
            "Option6", "Option7", "Option8", "Option9", "Option10"
        };

        var rows = new List<string[]>
        {
            header,
            TemplateRow("SingleChoice", "[EXAMPLE] What is the capital of Egypt?", "2", "1", "", "Cairo", "Alexandria", "Aswan"),
            TemplateRow("MultipleChoice", "[EXAMPLE] Which of these are rivers?", "3", "1|3", "", "Nile", "Sahara", "Amazon"),
            TemplateRow("TrueFalse", "[EXAMPLE] The Nile flows north.", "1", "True", ""),
            TemplateRow("FillBlank", "[EXAMPLE] The capital of France is", "1", "", "", "Paris"),
            TemplateRow("Matching", "[EXAMPLE] Match each capital to its country.", "4", "", "", "Cairo => Egypt", "Paris => France"),
            TemplateRow("Ordering", "[EXAMPLE] Order the steps of the water cycle.", "3", "", "", "Evaporation", "Condensation", "Precipitation"),
            TemplateRow("Written", "[EXAMPLE] Explain why the Nile matters.", "5", "", "Water and farming")
        };

        var builder = new StringBuilder();

        foreach (var row in rows)
        {
            builder.AppendLine(string.Join(",", row.Select(EscapeCsv)));
        }

        var encoding = new UTF8Encoding(true);

        return encoding.GetPreamble()
            .Concat(encoding.GetBytes(builder.ToString()))
            .ToArray();
    }

    // Takes the text out of the file. Nothing is saved, and the file itself
    // is not kept.
    public async Task<BankImportRequest?> ReadFileAsync(
        ClaimsPrincipal user,
        int lessonId,
        BankFileRequest file)
    {
        ArgumentNullException.ThrowIfNull(file);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        if (!await LessonExistsAsync(context, workspaceId, lessonId))
        {
            return null;
        }

        var result = await Task.Run(() => BankFileReader.Read(file));

        EnsureLength(result.Text);

        return result;
    }

    public async Task<BankImportPreview?> PreviewAsync(
        ClaimsPrincipal user,
        int lessonId,
        BankImportRequest request)
    {
        var analysis = await AnalyzeAsync(user, lessonId, request);

        if (analysis is null)
        {
            return null;
        }

        var rows = analysis.Rows;

        return new BankImportPreview
        {
            Note = analysis.Note,
            TotalRows = rows.Count,
            ValidCount = rows.Count(row =>
                row.Info.Status == BankImportStatus.Valid),
            DuplicateCount = rows.Count(row =>
                row.Info.Status == BankImportStatus.Duplicate),
            ErrorCount = rows.Count(row =>
                row.Info.Status == BankImportStatus.Error),
            Rows = rows.Select(row => row.Info).ToList()
        };
    }

    public async Task<BankImportResult?> ImportAsync(
        ClaimsPrincipal user,
        int lessonId,
        BankImportRequest request)
    {
        var rows = (await AnalyzeAsync(user, lessonId, request))?.Rows;

        if (rows is null)
        {
            return null;
        }

        var result = new BankImportResult
        {
            SkippedDuplicates = rows.Count(row =>
                row.Info.Status == BankImportStatus.Duplicate),
            SkippedErrors = rows.Count(row =>
                row.Info.Status == BankImportStatus.Error)
        };

        // Only the valid rows are imported. Every row was already
        // validated, and each one goes through the normal create method.
        foreach (var row in rows.Where(item => item.Request is not null))
        {
            var created = await _bankService.CreateItemAsync(
                user,
                lessonId,
                row.Request!);

            if (created is not null)
            {
                result.Imported++;
            }
        }

        return result;
    }

    private static void EnsureLength(string text)
    {
        if (text.Length > BankFiles.MaxCharacters)
        {
            throw new ValidationException(
                $"The file has more than {BankFiles.MaxCharacters:N0} " +
                "letters. Split it into smaller files.");
        }
    }

    private static Task<bool> LessonExistsAsync(
        ApplicationDbContext context,
        int workspaceId,
        int lessonId)
    {
        return context.Lessons.AnyAsync(lesson =>
            lesson.Id == lessonId &&
            lesson.WorkspaceId == workspaceId &&
            !lesson.IsArchived);
    }

    private async Task<Analysis?> AnalyzeAsync(
        ClaimsPrincipal user,
        int lessonId,
        BankImportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        if (string.IsNullOrWhiteSpace(request.Text))
        {
            throw new ValidationException("The file is empty.");
        }

        EnsureLength(request.Text);

        if (!await LessonExistsAsync(context, workspaceId, lessonId))
        {
            return null;
        }

        var existing = await context.QuestionBankItems
            .AsNoTracking()
            .Where(item =>
                item.WorkspaceId == workspaceId &&
                item.LessonId == lessonId &&
                !item.IsArchived)
            .Select(item => new { item.Type, item.Text })
            .ToListAsync();

        var seen = existing
            .Select(item => KeyOf(item.Type, item.Text))
            .ToHashSet();

        return request.IsTable
            ? new Analysis(AnalyzeTable(request.Text, seen), null)
            : AnalyzeText(request.Text, seen);
    }

    // Questions written as ordinary text (text, PDF and Word files).
    private static Analysis AnalyzeText(string text, HashSet<string> seen)
    {
        var parsed = QuestionTextParser.Parse(text);

        if (parsed.Questions.Count == 0)
        {
            throw new ValidationException(
                "No questions were found in this text.");
        }

        if (parsed.Questions.Count > MaxRows)
        {
            throw new ValidationException(
                $"The file has more than {MaxRows} questions.");
        }

        var rows = new List<ParsedRow>();

        foreach (var question in parsed.Questions)
        {
            var row = CheckRow(
                question.Line,
                question.Request,
                question.Problem,
                seen);

            if (row.Info.Status == BankImportStatus.Valid && !question.HasAnswer)
            {
                row.Info.Message =
                    "Ready, but no answer was found. You will mark the " +
                    "answers to it yourself.";
            }

            rows.Add(row);
        }

        return new Analysis(rows, parsed.Note);
    }

    private static List<ParsedRow> AnalyzeTable(
        string csv,
        HashSet<string> seen)
    {
        var table = ParseCsv(csv);

        if (table.Count == 0)
        {
            throw new ValidationException("The file is empty.");
        }

        var columns = ReadHeader(table[0]);
        var results = new List<ParsedRow>();

        for (var index = 1; index < table.Count; index++)
        {
            var cells = table[index];

            if (cells.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            var text = Cell(cells, columns.Text);

            // Rows of the template that are marked as examples are ignored.
            if (text.StartsWith(
                    ExamplePrefix,
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (results.Count >= MaxRows)
            {
                throw new ValidationException(
                    $"The file has more than {MaxRows} questions.");
            }

            // The row number is the line number in Excel (the header is 1).
            results.Add(ParseRow(index + 1, cells, columns, seen));
        }

        if (results.Count == 0)
        {
            throw new ValidationException(
                "The file has no questions to import.");
        }

        return results;
    }

    private static ParsedRow ParseRow(
        int rowNumber,
        string[] cells,
        Columns columns,
        HashSet<string> seen)
    {
        var text = Cell(cells, columns.Text);
        QuestionType? knownType = null;

        ParsedRow Fail(string message) => new()
        {
            Info = new BankImportRow
            {
                RowNumber = rowNumber,
                Type = knownType,
                Text = Shorten(text),
                Status = BankImportStatus.Error,
                Message = message
            }
        };

        var typeRaw = Cell(cells, columns.Type);
        var typeKey = new string(
            typeRaw.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

        if (!TypeNames.TryGetValue(typeKey, out var type))
        {
            return Fail(
                "Unknown question type. Use one of: SingleChoice, " +
                "MultipleChoice, TrueFalse, FillBlank, Matching, " +
                "Ordering, Written.");
        }

        knownType = type;

        if (string.IsNullOrWhiteSpace(text))
        {
            return Fail("The question text is empty.");
        }

        decimal points = 1;
        var pointsRaw = Cell(cells, columns.Points);

        if (pointsRaw.Length > 0 &&
            !decimal.TryParse(
                pointsRaw.Replace(',', '.'),
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out points))
        {
            return Fail("Points must be a number.");
        }

        var optionTexts = columns.Options
            .Select(index => Cell(cells, index))
            .Where(value => value.Length > 0)
            .ToList();

        var correct = Cell(cells, columns.Correct);

        var request = new SaveQuestionRequest
        {
            Type = type,
            Text = text,
            Points = points
        };

        switch (type)
        {
            case QuestionType.SingleChoice:
            case QuestionType.MultipleChoice:
                {
                    if (correct.Length == 0)
                    {
                        return Fail(
                            "The Correct column is empty. Write the number " +
                            "of the correct option.");
                    }

                    var numbers = new HashSet<int>();

                    foreach (var part in correct.Split(
                                 '|',
                                 StringSplitOptions.RemoveEmptyEntries |
                                 StringSplitOptions.TrimEntries))
                    {
                        if (!int.TryParse(
                                part,
                                NumberStyles.Integer,
                                CultureInfo.InvariantCulture,
                                out var number) ||
                            number < 1 ||
                            number > optionTexts.Count)
                        {
                            return Fail(
                                "Correct must contain option numbers between 1 " +
                                $"and {optionTexts.Count}, separated by |.");
                        }

                        numbers.Add(number);
                    }

                    request.Options = optionTexts
                        .Select((value, position) => new QuestionOptionDto
                        {
                            Text = value,
                            IsCorrect = numbers.Contains(position + 1)
                        })
                        .ToList();

                    break;
                }

            case QuestionType.TrueFalse:
                {
                    if (!TryParseBool(correct, out var isTrue))
                    {
                        return Fail("Correct must be True or False.");
                    }

                    request.Options = new List<QuestionOptionDto>
                {
                    new() { Text = "True", IsCorrect = isTrue },
                    new() { Text = "False", IsCorrect = !isTrue }
                };

                    break;
                }

            case QuestionType.FillBlank:
            case QuestionType.Ordering:
                request.Options = optionTexts
                    .Select(value => new QuestionOptionDto
                    {
                        Text = value,
                        IsCorrect = true
                    })
                    .ToList();
                break;

            case QuestionType.Matching:
                {
                    var pairs = new List<QuestionOptionDto>();

                    for (var position = 0;
                         position < optionTexts.Count;
                         position++)
                    {
                        var parts = optionTexts[position].Split(
                            new[] { "=>", "->" },
                            2,
                            StringSplitOptions.TrimEntries);

                        if (parts.Length != 2 ||
                            parts[0].Length == 0 ||
                            parts[1].Length == 0)
                        {
                            return Fail(
                                $"Option {position + 1} must look like: " +
                                "left side => right side.");
                        }

                        pairs.Add(new QuestionOptionDto
                        {
                            Text = parts[0],
                            MatchText = parts[1],
                            IsCorrect = true
                        });
                    }

                    request.Options = pairs;
                    break;
                }

            case QuestionType.Written:
                {
                    var model = Cell(cells, columns.Model);
                    request.ModelAnswer = model.Length > 0 ? model : null;
                    break;
                }
        }

        return CheckRow(rowNumber, request, null, seen);
    }

    // The last checks of a question, the same for every kind of file.
    private static ParsedRow CheckRow(
        int rowNumber,
        SaveQuestionRequest request,
        string? problem,
        HashSet<string> seen)
    {
        ParsedRow Row(BankImportStatus status, string message) => new()
        {
            Info = new BankImportRow
            {
                RowNumber = rowNumber,
                Type = request.Type,
                Text = Shorten(request.Text),
                Answer = Shorten(AnswerOf(request)),
                Status = status,
                Message = message
            },
            Request = status == BankImportStatus.Valid ? request : null
        };

        if (problem is not null)
        {
            return Row(BankImportStatus.Error, problem);
        }

        // The same rules as the question editor.
        var problems = new List<ValidationResult>();

        if (!Validator.TryValidateObject(
                request,
                new ValidationContext(request),
                problems,
                validateAllProperties: true))
        {
            return Row(BankImportStatus.Error, string.Join(
                " ",
                problems.Select(item => item.ErrorMessage)));
        }

        return seen.Add(KeyOf(request.Type, request.Text))
            ? Row(BankImportStatus.Valid, "Ready to import.")
            : Row(
                BankImportStatus.Duplicate,
                "A question with the same type and text " +
                "already exists, so it is skipped.");
    }

    private static string AnswerOf(SaveQuestionRequest request) =>
        request.Type switch
        {
            QuestionType.Written => request.ModelAnswer ?? string.Empty,
            QuestionType.Matching => string.Join(" | ", request.Options
                .Select(option => $"{option.Text} = {option.MatchText}")),
            _ => string.Join(" | ", request.Options
                .Where(option => option.IsCorrect)
                .Select(option => option.Text))
        };

    private static Columns ReadHeader(string[] header)
    {
        var names = header.Select(NormalizeHeader).ToList();

        var typeColumn = names.IndexOf("type");
        var textColumn = names.IndexOf("question");

        if (textColumn < 0)
        {
            textColumn = names.IndexOf("text");
        }

        if (typeColumn < 0 || textColumn < 0)
        {
            throw new ValidationException(
                "The first row must contain the columns Type and " +
                "Question. Download the template and keep its first row.");
        }

        var options = new List<(int Number, int Index)>();

        for (var index = 0; index < names.Count; index++)
        {
            if (names[index].StartsWith("option") &&
                int.TryParse(names[index][6..], out var number) &&
                number >= 1)
            {
                options.Add((number, index));
            }
        }

        return new Columns
        {
            Type = typeColumn,
            Text = textColumn,
            Points = names.IndexOf("points"),
            Correct = names.IndexOf("correct"),
            Model = names.IndexOf("modelanswer"),
            Options = options
                .OrderBy(option => option.Number)
                .Select(option => option.Index)
                .ToList()
        };
    }

    private static List<string[]> ParseCsv(string text)
    {
        text = text.TrimStart('\uFEFF');

        var firstLine = text.Split('\n')[0];

        // Excel in some languages saves with ; or a tab, not a comma.
        var delimiter = new[] { ',', ';', '\t' }
            .OrderByDescending(
                candidate => firstLine.Count(character => character == candidate))
            .First();

        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;

        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];

            if (inQuotes)
            {
                if (character == '"')
                {
                    if (index + 1 < text.Length && text[index + 1] == '"')
                    {
                        field.Append('"');
                        index++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(character);
                }
            }
            else if (character == '"' && field.Length == 0)
            {
                inQuotes = true;
            }
            else if (character == delimiter)
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (character == '\r')
            {
                // Handled together with the line feed.
            }
            else if (character == '\n')
            {
                row.Add(field.ToString());
                field.Clear();
                rows.Add(row.ToArray());
                row.Clear();
            }
            else
            {
                field.Append(character);
            }
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row.ToArray());
        }

        return rows;
    }

    private static bool TryParseBool(string raw, out bool value)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "true":
            case "t":
            case "yes":
            case "y":
            case "1":
            case "صح":
                value = true;
                return true;

            case "false":
            case "f":
            case "no":
            case "n":
            case "0":
            case "غلط":
            case "خطأ":
            case "خطا":
                value = false;
                return true;

            default:
                value = false;
                return false;
        }
    }

    private static string[] TemplateRow(params string[] values)
    {
        var row = new string[15];

        for (var index = 0; index < row.Length; index++)
        {
            row[index] = index < values.Length ? values[index] : string.Empty;
        }

        return row;
    }

    private static string EscapeCsv(string value)
    {
        if (value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0)
        {
            return value;
        }

        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static string Cell(string[] cells, int index)
    {
        return index >= 0 && index < cells.Length
            ? cells[index].Trim()
            : string.Empty;
    }

    private static string NormalizeHeader(string value)
    {
        return new string(value.Where(char.IsLetterOrDigit).ToArray())
            .ToLowerInvariant();
    }

    private static string KeyOf(QuestionType type, string text)
    {
        var normalized = string.Join(
            ' ',
            text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .ToLowerInvariant();

        return $"{(int)type}|{normalized}";
    }

    private static string Shorten(string text)
    {
        return text.Length <= 120 ? text : text[..120] + "...";
    }

    private static async Task<int> GetWorkspaceIdAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (user.Identity?.IsAuthenticated != true ||
            string.IsNullOrWhiteSpace(userId) ||
            !user.IsInRole(AppRoles.Teacher))
        {
            throw new UnauthorizedAccessException();
        }

        // Same rule as the other services: the teacher's first active
        // owned workspace.
        var workspaceId = await context.Workspaces
            .Where(workspace =>
                workspace.IsActive &&
                workspace.OwnerUserId == userId &&
                workspace.Members.Any(member =>
                    member.UserId == userId &&
                    member.IsActive))
            .OrderBy(workspace => workspace.Id)
            .Select(workspace => (int?)workspace.Id)
            .FirstOrDefaultAsync();

        return workspaceId
            ?? throw new UnauthorizedAccessException(
                "No accessible workspace was found.");
    }

    private sealed class Columns
    {
        public int Type { get; init; }

        public int Text { get; init; }

        public int Points { get; init; }

        public int Correct { get; init; }

        public int Model { get; init; }

        public List<int> Options { get; init; } = [];
    }

    private sealed record Analysis(List<ParsedRow> Rows, string? Note);

    private sealed class ParsedRow
    {
        public BankImportRow Info { get; init; } = new();

        public SaveQuestionRequest? Request { get; init; }
    }
}
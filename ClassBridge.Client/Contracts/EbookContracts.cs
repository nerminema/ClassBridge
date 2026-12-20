namespace ClassBridge.Client.Contracts;

// The numbers match ClassBridge.Models.EbookFieldKind.
public enum EbookFieldType
{
    Blank = 0,
    Written = 1,
    Choice = 2
}

public sealed class EbookFieldView
{
    public int Id { get; set; }

    public EbookFieldType Type { get; set; }

    // Fractions (0 to 1) of the page image, from the top left.
    public double X { get; set; }

    public double Y { get; set; }

    public double Width { get; set; }

    public double Height { get; set; }

    public string? Label { get; set; }

    public string? GroupKey { get; set; }

    // Teacher view only.
    public string? AnswerKey { get; set; }

    public decimal Points { get; set; } = 1;

    // Written answers: the student may also upload a photo or PDF of
    // their working.
    public bool AllowUpload { get; set; }

    // Teacher view only: the question printed by this space.
    public string? QuestionText { get; set; }
}

// A photo or PDF a student uploaded for one written answer.
public sealed class EbookAnswerFile
{
    public string Name { get; set; } = string.Empty;

    public bool IsImage { get; set; }
}

public static class EbookUploadLimits
{
    public const long MaxBytes = 10 * 1024 * 1024;

    public const string Accept = ".jpg,.jpeg,.png,.pdf";
}

public sealed class EbookPageView
{
    public int PageNumber { get; set; }

    public int WidthPx { get; set; }

    public int HeightPx { get; set; }

    // False for a scan: the teacher draws the answer spaces.
    public bool HasText { get; set; }

    public List<EbookFieldView> Fields { get; set; } = [];
}

public sealed class EbookEditorView
{
    public int Id { get; set; }

    public int MaterialId { get; set; }

    public int LessonId { get; set; }

    public string Title { get; set; } = string.Empty;

    // Processing, Ready or Failed.
    public string Status { get; set; } = "Processing";

    public string? Error { get; set; }

    public bool IsPublished { get; set; }

    public int AttemptCount { get; set; }

    public decimal TotalPoints { get; set; }

    public List<EbookPageView> Pages { get; set; } = [];
}

public sealed class EbookFieldSave
{
    // Zero creates a new field.
    public int Id { get; set; }

    public int PageNumber { get; set; }

    public EbookFieldType Type { get; set; }

    public double X { get; set; }

    public double Y { get; set; }

    public double Width { get; set; }

    public double Height { get; set; }

    public string? Label { get; set; }

    public string? GroupKey { get; set; }

    public string? AnswerKey { get; set; }

    public decimal Points { get; set; } = 1;

    public bool AllowUpload { get; set; }

    public string? QuestionText { get; set; }
}

public sealed class EbookFieldResult
{
    public int FieldId { get; set; }

    // Null while a teacher still has to mark it.
    public decimal? Points { get; set; }

    public decimal MaxPoints { get; set; }

    public bool? IsCorrect { get; set; }

    public string? Feedback { get; set; }
}

public sealed class EbookStudentView
{
    public int EbookId { get; set; }

    public int LessonId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string WatermarkText { get; set; } = string.Empty;

    public bool HasAnswerKey { get; set; }

    public List<EbookPageView> Pages { get; set; } = [];

    public int AttemptId { get; set; }

    public int AttemptNumber { get; set; }

    // InProgress, AwaitingMarking or Graded.
    public string Status { get; set; } = "InProgress";

    public decimal Score { get; set; }

    public decimal MaxScore { get; set; }

    // Saved answers by field id.
    public Dictionary<int, string> Answers { get; set; } = [];

    // Uploaded photos and PDFs by field id.
    public Dictionary<int, EbookAnswerFile> Files { get; set; } = [];

    // Present once submitted.
    public Dictionary<int, EbookFieldResult> Results { get; set; } = [];

    // Set when this is homework: only the chosen pages are shown.
    public int? HomeworkId { get; set; }

    public string? HomeworkTitle { get; set; }

    public DateTime? HomeworkDueAtUtc { get; set; }
}

// A published ebook a teacher can pick for homework.
public sealed class EbookOption
{
    public int EbookId { get; set; }

    public string Title { get; set; } = string.Empty;

    // The group of the lesson it belongs to.
    public int? GroupId { get; set; }

    public string? GroupName { get; set; }

    public bool IsPublished { get; set; }

    public List<EbookPageOption> Pages { get; set; } = [];
}

public sealed class EbookPageOption
{
    public int Number { get; set; }

    // Points that can be earned on the page.
    public decimal Points { get; set; }
}

// "1-3,5" and {1, 2, 3, 5}, both ways.
public static class EbookPageList
{
    public static HashSet<int>? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var pages = new HashSet<int>();

        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var bounds = part.Split('-', StringSplitOptions.TrimEntries);

            if (bounds.Length == 1 && int.TryParse(bounds[0], out var one))
            {
                pages.Add(one);
            }
            else if (bounds.Length == 2 &&
                     int.TryParse(bounds[0], out var from) &&
                     int.TryParse(bounds[1], out var to) &&
                     from <= to && to - from < 1000)
            {
                for (var page = from; page <= to; page++)
                {
                    pages.Add(page);
                }
            }
        }

        return pages;
    }

    public static string Format(IEnumerable<int> pages)
    {
        var sorted = pages.Distinct().OrderBy(page => page).ToList();
        var parts = new List<string>();

        for (var i = 0; i < sorted.Count;)
        {
            var j = i;

            while (j + 1 < sorted.Count && sorted[j + 1] == sorted[j] + 1)
            {
                j++;
            }

            parts.Add(j > i ? $"{sorted[i]}-{sorted[j]}" : sorted[i].ToString());
            i = j + 1;
        }

        return string.Join(",", parts);
    }
}

// A teacher turns some pages of an ebook into homework.
public sealed class EbookHomeworkRequest
{
    public string? Title { get; set; }

    public List<int> Pages { get; set; } = [];

    public DateTime DueAtUtc { get; set; }
}

public sealed class EbookAttemptRow
{
    public int AttemptId { get; set; }

    public int StudentId { get; set; }

    public string StudentName { get; set; } = string.Empty;

    public int AttemptNumber { get; set; }

    public string Status { get; set; } = string.Empty;

    public decimal Score { get; set; }

    public decimal MaxScore { get; set; }

    public DateTime? SubmittedAtUtc { get; set; }
}

public sealed class EbookMarkAnswer
{
    public int FieldId { get; set; }

    public int PageNumber { get; set; }

    public EbookFieldType Type { get; set; }

    public string? Label { get; set; }

    // The question printed next to the answer space, when it was found.
    public string? Question { get; set; }

    public string? Answer { get; set; }

    // The student's uploaded photo or PDF, opened at
    // api/ebooks/attempts/{attemptId}/fields/{fieldId}/file.
    public EbookAnswerFile? File { get; set; }

    public string? AnswerKey { get; set; }

    public decimal MaxPoints { get; set; }

    public decimal? Points { get; set; }

    public string? Feedback { get; set; }
}

public sealed class EbookAttemptMarking
{
    public int AttemptId { get; set; }

    public int EbookId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string StudentName { get; set; } = string.Empty;

    public int AttemptNumber { get; set; }

    public string Status { get; set; } = string.Empty;

    public decimal Score { get; set; }

    public decimal MaxScore { get; set; }

    public List<EbookMarkAnswer> Answers { get; set; } = [];
}

public sealed class EbookMarkSave
{
    public int FieldId { get; set; }

    public decimal Points { get; set; }

    public string? Feedback { get; set; }
}

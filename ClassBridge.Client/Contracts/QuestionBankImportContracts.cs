namespace ClassBridge.Client.Contracts;

public enum BankImportStatus
{
    Valid = 0,
    Duplicate = 1,
    Error = 2
}

public static class BankFiles
{
    public const long MaxBytes = 10 * 1024 * 1024;

    // Enough for the 500 questions one import can hold.
    public const int MaxCharacters = 200_000;

    public const string Accept = ".txt,.pdf,.docx,.md,.csv";
}

// An uploaded file, sent once so the server can take the text out of it.
public sealed class BankFileRequest
{
    public string FileName { get; set; } = string.Empty;

    public byte[] Content { get; set; } = [];
}

// The text of a file. The teacher can correct it before importing.
public sealed class BankImportRequest
{
    public string Text { get; set; } = string.Empty;

    // True for a CSV file made from the template, false for written text.
    public bool IsTable { get; set; }
}

public sealed class BankImportRow
{
    public int RowNumber { get; set; }

    public QuestionType? Type { get; set; }

    public string Text { get; set; } = string.Empty;

    public string Answer { get; set; } = string.Empty;

    public BankImportStatus Status { get; set; }

    public string Message { get; set; } = string.Empty;
}

public sealed class BankImportPreview
{
    public int TotalRows { get; set; }

    public int ValidCount { get; set; }

    public int DuplicateCount { get; set; }

    public int ErrorCount { get; set; }

    // Something the teacher should know, such as text that was left out.
    public string? Note { get; set; }

    public List<BankImportRow> Rows { get; set; } = [];
}

public sealed class BankImportResult
{
    public int Imported { get; set; }

    public int SkippedDuplicates { get; set; }

    public int SkippedErrors { get; set; }
}

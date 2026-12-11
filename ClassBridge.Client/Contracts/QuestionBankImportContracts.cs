namespace ClassBridge.Client.Contracts;

public enum BankImportStatus
{
    Valid = 0,
    Duplicate = 1,
    Error = 2
}

public sealed class BankImportRequest
{
    public string Csv { get; set; } = string.Empty;
}

public sealed class BankImportRow
{
    public int RowNumber { get; set; }

    public QuestionType? Type { get; set; }

    public string Text { get; set; } = string.Empty;

    public BankImportStatus Status { get; set; }

    public string Message { get; set; } = string.Empty;
}

public sealed class BankImportPreview
{
    public int TotalRows { get; set; }

    public int ValidCount { get; set; }

    public int DuplicateCount { get; set; }

    public int ErrorCount { get; set; }

    public List<BankImportRow> Rows { get; set; } = [];
}

public sealed class BankImportResult
{
    public int Imported { get; set; }

    public int SkippedDuplicates { get; set; }

    public int SkippedErrors { get; set; }
}
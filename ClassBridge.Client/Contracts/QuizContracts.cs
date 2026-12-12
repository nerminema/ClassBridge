namespace ClassBridge.Client.Contracts;

public enum QuizStatus
{
    Draft = 0,
    Upcoming = 1,
    Available = 2,
    Closed = 3
}

public sealed class QuizListItem
{
    public int Id { get; set; }

    // Null means every student in the workspace may take the quiz.
    public int? GroupId { get; set; }

    public string? GroupName { get; set; }

    public string Title { get; set; } = string.Empty;

    public DateTime AvailableFromUtc { get; set; }

    public DateTime AvailableUntilUtc { get; set; }

    public int DurationMinutes { get; set; }

    public int? MaxAttempts { get; set; }

    public decimal PassingPercent { get; set; }

    public bool IsPublished { get; set; }

    public QuizStatus Status { get; set; }
}

public sealed class QuizListResponse
{
    public List<QuizListItem> Items { get; set; } = [];

    public int TotalCount { get; set; }

    public int Page { get; set; }

    public int PageSize { get; set; }
}
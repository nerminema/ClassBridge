namespace ClassBridge.Client.Contracts;

public sealed class GradeRevisionItem
{
    public decimal OldScore { get; set; }
    public decimal NewScore { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime ChangedAtUtc { get; set; }
}

public sealed class ReviseGradeRequest
{
    public decimal NewScore { get; set; }
    public string Reason { get; set; } = string.Empty;
}
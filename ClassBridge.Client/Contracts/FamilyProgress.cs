namespace ClassBridge.Client.Contracts;

// ProfileId is negative for a confirmed child who isn't in any class yet.
public sealed record FamilyChild(string Name, int ProfileId, StudentProgressResponse Progress,
    List<FamilySession> Sessions)
{
    public FamilyPayments Payments { get; init; } = new();
}
public sealed record FamilySession(string Title, DateTime StartsAtUtc, AttendanceStatus Status,
    int WorkspaceId, string WorkspaceName, string ZoneId, int Threshold);

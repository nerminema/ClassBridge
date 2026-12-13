namespace ClassBridge.Client.Contracts;

public sealed record FamilyChild(string Name, int ProfileId, StudentProgressResponse Progress,
    List<FamilySession> Sessions);
public sealed record FamilySession(string Title, DateTime StartsAtUtc, AttendanceStatus Status);

namespace ClassBridge.Client.Contracts;

public enum AttendanceAccess { Blocked = 1, View, Mark, Correct }

public sealed record AssistantAccess(int MemberId, string Name, string Email, string GroupName,
    AttendanceAccess Level, bool ManageStudents);
public sealed record ChangeAssistantAccess(int MemberId, AttendanceAccess Expected, bool ExpectedManageStudents, AttendanceAccess Level, bool ManageStudents);

namespace ClassBridge.Client.Contracts;

// Shared by the pages and the services of organization accounts.

public enum OrganizationMemberKind
{
    Owner = 1,
    Manager = 2,
    Teacher = 3,
    Assistant = 4
}

public enum PayslipMethod
{
    Manual = 1,
    Percent = 2
}

public enum PriceRequestStatus
{
    Pending = 1,
    Accepted = 2,
    Rejected = 3,
    Cancelled = 4,

    // The teacher changed the price themselves before answering.
    Superseded = 5
}

// What the signed-in account is inside an organization. Everyone who is
// not in one gets None, and their pages look as before.
public sealed record OrganizationContext(
    string? Name = null,
    OrganizationMemberKind? Kind = null,
    bool CanManagePeople = false,
    bool CanManageGroups = false,
    bool CanManageMoney = false,
    bool CanSendAnnouncements = false,
    bool MaySeeEarnings = false,
    bool HasNotices = false)
{
    public static readonly OrganizationContext None = new();

    public bool IsMember => Kind is not null;

    // The owner or a manager.
    public bool IsStaff => Kind is OrganizationMemberKind.Owner or OrganizationMemberKind.Manager;

    public bool IsTeacher => Kind == OrganizationMemberKind.Teacher;
}

public sealed class OrganizationOperationException(int statusCode, string message)
    : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

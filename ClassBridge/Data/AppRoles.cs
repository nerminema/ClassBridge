namespace ClassBridge.Data;

public static class AppRoles
{
    public const string Teacher = "Teacher";
    public const string Assistant = "Assistant";
    public const string Student = "Student";
    public const string Parent = "Parent";

    // Platform administrator: manages every workspace, user and payment.
    public const string Admin = "Admin";

    public static readonly string[] All =
    [
        Teacher,
        Assistant,
        Student,
        Parent,
        Admin
    ];

    // The account types a person has inside a workspace (not Admin).
    public static readonly string[] AccountTypes =
    [
        Teacher,
        Assistant,
        Student,
        Parent
    ];
}
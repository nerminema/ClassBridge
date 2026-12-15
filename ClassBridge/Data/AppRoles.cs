namespace ClassBridge.Data;

public static class AppRoles
{
    public const string Teacher = "Teacher";
    public const string Assistant = "Assistant";
    public const string Student = "Student";
    public const string Parent = "Parent";

    // For [Authorize(Roles = ...)] on teaching work assistants share with
    // the teacher. The services still limit assistants to their groups.
    public const string Staff = Teacher + "," + Assistant;

    // Platform administrator: manages every workspace, user and payment.
    public const string Admin = "Admin";

    // Brings teachers to ClassBridge and earns part of its fee on their
    // payments. Only admins create these accounts.
    public const string Referrer = "Referrer";

    public static readonly string[] All =
    [
        Teacher,
        Assistant,
        Student,
        Parent,
        Admin,
        Referrer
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
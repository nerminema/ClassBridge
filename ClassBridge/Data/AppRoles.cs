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

    // A centre's owner, and the staff the owner lets manage it. Its
    // teachers and assistants keep the Teacher and Assistant roles.
    public const string Organization = "Organization";

    public const string OrganizationManager = "OrganizationManager";

    // For [Authorize(Roles = ...)] on organization pages.
    public const string OrganizationStaff = Organization + "," + OrganizationManager;

    public static readonly string[] All =
    [
        Teacher,
        Assistant,
        Student,
        Parent,
        Admin,
        Referrer,
        Organization,
        OrganizationManager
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
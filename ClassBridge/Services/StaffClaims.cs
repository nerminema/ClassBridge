namespace ClassBridge.Services;

// User claims behind teacher-created assistant accounts.
public static class StaffClaims
{
    // Value: the workspace id. The assistant joins every group made there.
    public const string AllGroups = "cb:all-groups";

    // Set until the assistant replaces the password the teacher gave them.
    public const string TempPassword = "cb:temp-password";
}

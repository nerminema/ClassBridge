namespace ClassBridge.Data;

public static class AppRoles
{
    public const string Teacher = "Teacher";
    public const string Assistant = "Assistant";
    public const string Student = "Student";
    public const string Parent = "Parent";

    public static readonly string[] All =
    [
        Teacher,
        Assistant,
        Student,
        Parent
    ];
}
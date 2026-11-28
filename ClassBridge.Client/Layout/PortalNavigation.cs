using System.Security.Claims;

namespace ClassBridge.Client.Layout;

public sealed record PortalNavigationItem(
    string Group,
    string Label,
    string Icon,
    string? Route,
    bool Enabled,
    string Roles);

public static class PortalNavigation
{
    public static readonly IReadOnlyList<PortalNavigationItem> Items =
    [
        new("Workspace", "Dashboard", "dashboard", null, true, "Teacher,Assistant,Student,Parent"),
        new("Administration", "Registration approvals", "approval", "/registration-approvals", false, "Teacher,Assistant"),
        new("Administration", "Users and permissions", "students", "/users", false, "Teacher"),
        new("Administration", "Students", "students", "/students", true, "Teacher"),
        new("Administration", "Parents", "groups", "/parents", false, "Teacher"),
        new("Administration", "Teaching groups", "groups", "/groups", false, "Teacher,Assistant"),
        new("Administration", "Academic schedule", "calendar", "/schedule", false, "Teacher,Assistant"),
        new("Teaching", "Learning materials", "materials", "/teacher/materials", false, "Teacher,Assistant"),
        new("Teaching", "Homework", "homework", "/teacher/homework", false, "Teacher,Assistant"),
        new("Teaching", "Quizzes", "quiz", "/teacher/quizzes", false, "Teacher,Assistant"),
        new("Teaching", "Attendance", "attendance", "/teacher/attendance", false, "Teacher,Assistant"),
        new("Teaching", "Gradebook", "grades", "/teacher/gradebook", false, "Teacher"),
        new("My learning", "Groups and materials", "materials", "/student/groups", false, "Student"),
        new("My learning", "My homework", "homework", "/student/homework", false, "Student"),
        new("My learning", "My quizzes", "quiz", "/student/quizzes", false, "Student"),
        new("My learning", "Grades and attendance", "grades", "/student/performance", false, "Student"),
        new("My family", "Children and progress", "students", "/parent/children", false, "Parent"),
        new("My family", "Child attendance", "attendance", "/parent/attendance", false, "Parent"),
        new("My family", "Monthly reports", "report", "/parent/reports", false, "Parent"),
        new("Communication", "Announcements", "announcement", "/announcements", false, "Teacher,Assistant"),
        new("Communication", "Notifications", "notification", "/notifications", false, "Teacher,Assistant,Student,Parent"),
        new("Communication", "Messages", "message", "/messages", false, "Teacher,Assistant,Student,Parent"),
        new("Reports", "Academic reports", "report", "/reports/academic", false, "Teacher"),
        new("Reports", "Attendance alerts", "attendance", "/reports/attendance", false, "Teacher,Assistant"),
        new("Reports", "Monthly report generator", "report", "/reports/monthly", false, "Teacher"),
        new("Settings", "Workspace settings", "settings", "/settings", false, "Teacher"),
        new("Settings", "Google Forms", "quiz", "/settings/google-forms", false, "Teacher")
    ];

    public static IEnumerable<PortalNavigationItem> ForUser(ClaimsPrincipal user) =>
        Items.Where(item => item.Roles.Split(',').Any(user.IsInRole));

    public static string DashboardFor(ClaimsPrincipal user)
    {
        if (user.IsInRole("Teacher")) return "/teacher/dashboard";
        if (user.IsInRole("Assistant")) return "/assistant/dashboard";
        if (user.IsInRole("Student")) return "/student/dashboard";
        if (user.IsInRole("Parent")) return "/parent/dashboard";
        return "/account/login";
    }

    public static string RoleLabel(ClaimsPrincipal user)
    {
        foreach (var role in new[] { "Teacher", "Assistant", "Student", "Parent" })
            if (user.IsInRole(role)) return role;
        return "Account";
    }

    public static string TitleFor(string relativePath)
    {
        var path = "/" + relativePath.Split('?', '#')[0].Trim('/');
        if (path.EndsWith("/dashboard", StringComparison.OrdinalIgnoreCase))
            return "Dashboard";
        if (path.Equals("/layout-preview", StringComparison.OrdinalIgnoreCase))
            return "Layout preview";
        return Items.Where(item => item.Route is not null)
            .OrderByDescending(item => item.Route!.Length)
            .FirstOrDefault(item =>
                path.Equals(item.Route, StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(item.Route + "/", StringComparison.OrdinalIgnoreCase))
            ?.Label ?? "Workspace";
    }
}

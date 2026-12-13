using System.Security.Claims;

namespace ClassBridge.Client.Layout;

/// <summary>
/// One sidebar entry.
/// <paramref name="Roles"/>: who sees the entry at all.
/// <paramref name="EnabledRoles"/>: who can open it; everyone else sees it locked ("Soon").
/// An empty value means the section is not built yet and is locked for everyone.
/// <paramref name="Also"/>: extra URL prefixes that belong to this entry (pages reached from it).
/// <paramref name="FullPageLoad"/>: the route is a server Razor Page, not a Blazor page.
/// </summary>
public sealed record PortalNavigationItem(
    string Group,
    string Label,
    string Icon,
    string? Route,
    string Roles,
    string EnabledRoles,
    string[]? Also = null,
    bool FullPageLoad = false)
{
    public bool IsEnabledFor(ClaimsPrincipal user) =>
        EnabledRoles.Split(',', StringSplitOptions.RemoveEmptyEntries).Any(user.IsInRole);
}

public static class PortalNavigation
{
    private const string Everyone = "Teacher,Assistant,Student,Parent";
    private const string Staff = "Teacher,Assistant";
    private const string Teacher = "Teacher";
    private const string Student = "Student";
    private const string Parent = "Parent";
    private const string Admin = "Admin";
    private const string NotBuilt = "";

    public static readonly IReadOnlyList<PortalNavigationItem> Items =
    [
        new("Platform admin", "Overview", "dashboard", "/admin", Admin, Admin),
        new("Platform admin", "Users", "students", "/admin/users", Admin, Admin),
        new("Platform admin", "Groups", "groups", "/admin/groups", Admin, Admin),
        new("Platform admin", "Payments", "report", "/admin/payments", Admin, Admin),
        new("Platform admin", "Payouts", "grades", "/admin/payouts", Admin, Admin),
        new("Platform admin", "Payment settings", "settings", "/admin/providers", Admin, Admin),
        new("Platform admin", "Audit log", "approval", "/admin/audit", Admin, Admin),

        new("Workspace", "Dashboard", "dashboard", null, Everyone, Everyone),

        new("Administration", "Users and permissions", "students", "/users", Teacher, Teacher),
        new("Administration", "Students", "students", "/students", Teacher, Teacher),
        new("Administration", "Parents", "students", "/parents", Teacher, Teacher),
        new("Administration", "Parent links", "approval", "/parents/links", Teacher, Teacher),
        new("Administration", "Staff", "students", "/staff", Teacher, Teacher),
        new("Administration", "Teaching groups", "groups", "/groups", Staff, Staff, ["/join"]),
        new("Administration", "Subjects", "materials", "/subjects", Teacher, Teacher),
        new("Administration", "Academic terms", "calendar", "/terms", Teacher, Teacher),
        new("Administration", "Academic schedule", "calendar", "/sessions", Staff, Teacher),

        new("Teaching", "Learning materials", "materials", "/lessons", Staff, Teacher),
        new("Teaching", "Assessments", "grades", "/teacher/assessments", Teacher, Teacher),
        new("Teaching", "Assignments", "homework", "/assignments", Staff, Teacher),
        new("Teaching", "Quizzes", "quiz", "/quizzes", Staff, Teacher, ["/attempts"]),
        new("Teaching", "Attendance", "attendance", "/attendance", Staff, Staff),
        new("Teaching", "Gradebook", "grades", "/teacher/gradebook", Teacher, Teacher),
        new("Teaching", "Grade publication", "grades", "/teacher/grade-publication", Teacher, Teacher),
        new("Teaching", "Grade revisions", "grades", "/teacher/grade-revisions", Teacher, Teacher),

        new("My learning", "Groups and materials", "materials", "/student/groups", Student, Student,
            ["/groups", "/join", "/student/lessons"]),
        new("My learning", "My homework", "homework", "/student/homework", Student, Student),
        new("My learning", "My quizzes", "quiz", "/student/quizzes", Student, Student, ["/student/attempts"]),
        new("My learning", "My grades", "grades", "/student/performance", Student, Student),
        new("My learning", "Attendance", "attendance", "/attendance/summary", Student, Student),

        new("My family", "Children and progress", "students", "/parent/children", Parent, Parent),
        new("My family", "Child attendance", "attendance", "/parent/attendance", Parent, Parent),
        new("My family", "Payments", "report", "/parent/payments", Parent, Parent),
        new("My family", "Monthly reports", "report", "/parent/reports", Parent, Parent),
        new("My family", "Teacher reports", "report", "/family/reports", Parent, Parent, FullPageLoad: true),

        new("Communication", "Announcements", "announcement", "/announcements", Staff, Teacher),
        new("Communication", "Notifications", "notification", "/notifications", Everyone, Everyone),
        new("Communication", "Messages", "message", "/conversations", Everyone, Everyone),
        new("Communication", "Complaints", "report", "/complaints", Everyone, Everyone),

        new("Reports", "Academic reports", "report", "/reports/academic", Teacher, Teacher, FullPageLoad: true),
        new("Reports", "Attendance summary", "attendance", "/attendance/summary", Staff, Staff),
        new("Reports", "Monthly report generator", "report", "/reports/monthly", Teacher, Teacher, FullPageLoad: true),

        new("Settings", "Notification preferences", "notification", "/notification-preferences", Everyone, Everyone),
        new("Settings", "Email delivery log", "message", "/notification-deliveries", Teacher, Teacher),
        new("Settings", "Google Forms", "quiz", "/settings/google-forms", Teacher, Teacher, FullPageLoad: true),
        new("Settings", "Email settings", "settings", "/settings/email", Teacher, Teacher, FullPageLoad: true),
        new("Settings", "Audit log", "approval", "/audit", Teacher, Teacher),
        new("Settings", "Archived records", "report", "/archive", Teacher, Teacher),
        new("Settings", "Workspace settings", "settings", "/settings", Teacher, Teacher),
    ];

    public static IEnumerable<PortalNavigationItem> ForUser(ClaimsPrincipal user) =>
        Items.Where(item => item.Roles.Split(',').Any(user.IsInRole));

    /// <summary>The open entry for the current page: the longest matching route or prefix.</summary>
    public static PortalNavigationItem? ActiveItem(ClaimsPrincipal user, string relativePath)
    {
        var path = Normalize(relativePath);
        return BestMatch(ForUser(user).Where(item => item.IsEnabledFor(user)), path, DashboardFor(user));
    }

    public static string DashboardFor(ClaimsPrincipal user)
    {
        if (user.IsInRole("Admin")) return "/admin";
        if (user.IsInRole("Teacher")) return "/teacher/dashboard";
        if (user.IsInRole("Assistant")) return "/assistant/dashboard";
        if (user.IsInRole("Student")) return "/student/dashboard";
        if (user.IsInRole("Parent")) return "/parent/dashboard";
        return "/account/login";
    }

    public static string RoleLabel(ClaimsPrincipal user)
    {
        foreach (var role in new[] { "Admin", "Teacher", "Assistant", "Student", "Parent" })
            if (user.IsInRole(role)) return role;
        return "Account";
    }

    public static string TitleFor(string relativePath)
    {
        var path = Normalize(relativePath);
        if (path.EndsWith("/dashboard", StringComparison.OrdinalIgnoreCase))
            return "Dashboard";
        if (path.Equals("/layout-preview", StringComparison.OrdinalIgnoreCase))
            return "Layout preview";
        return BestMatch(Items.Where(item => item.EnabledRoles.Length > 0), path, dashboard: null)?.Label
               ?? "Workspace";
    }

    private static PortalNavigationItem? BestMatch(
        IEnumerable<PortalNavigationItem> items, string path, string? dashboard)
    {
        PortalNavigationItem? best = null;
        int bestLength = -1;
        bool bestIsRoute = false;

        foreach (var item in items)
        {
            var route = item.Route ?? dashboard;
            if (route is not null) Consider(item, route, isRoute: true);
            foreach (var prefix in item.Also ?? []) Consider(item, prefix, isRoute: false);
        }

        return best;

        void Consider(PortalNavigationItem item, string prefix, bool isRoute)
        {
            bool matches = path.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                           path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase);
            if (!matches) return;
            // Longer prefixes win; on a tie an entry's own route beats an "Also" prefix.
            if (prefix.Length > bestLength || (prefix.Length == bestLength && isRoute && !bestIsRoute))
            {
                best = item;
                bestLength = prefix.Length;
                bestIsRoute = isRoute;
            }
        }
    }

    private static string Normalize(string relativePath) =>
        "/" + relativePath.Split('?', '#')[0].Trim('/');
}

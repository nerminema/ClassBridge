using System.Security.Claims;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Layout;

/// <summary>
/// One navigation entry.
/// <paramref name="Menu"/>: the top-bar tab it sits under. Two menus are not tabs:
/// <see cref="PortalNavigation.ChatMenu"/> (the chat icon) and
/// <see cref="PortalNavigation.AccountMenu"/> (the avatar).
/// <paramref name="Also"/>: extra URL prefixes that belong to this entry (pages reached from it).
/// <paramref name="FullPageLoad"/>: the route is a server Razor Page, not a Blazor page.
/// </summary>
public sealed record PortalNavigationItem(
    string Menu,
    string Label,
    string Icon,
    string Route,
    string Roles,
    string[]? Also = null,
    bool FullPageLoad = false);

public static class PortalNavigation
{
    public const string ChatMenu = "Communication tools";
    public const string AccountMenu = "Settings";

    private const string Everyone = "Teacher,Assistant,Student,Parent,Organization,OrganizationManager";
    private const string OrganizationStaff = "Organization,OrganizationManager";
    private const string Staff = "Teacher,Assistant";
    private const string Teacher = "Teacher";
    private const string Assistant = "Assistant";
    private const string Student = "Student";
    private const string Parent = "Parent";
    private const string Admin = "Admin";
    private const string Family = "Student,Parent";

    // The order here is the order of the tabs and of the entries inside them.
    // Assistants answer messages parents send them; they get no Complaints yet.
    public static readonly IReadOnlyList<PortalNavigationItem> Items =
    [
        new("Overview", "Overview", "dashboard", "/admin", Admin),
        new("Users", "Users", "students", "/admin/users", Admin),
        new("All groups", "All groups", "groups", "/admin/groups", Admin),
        new("Organizations", "Organizations", "students", "/admin/organizations", Admin),
        new("Money", "Payments", "report", "/admin/payments", Admin),
        new("Money", "Payouts", "grades", "/admin/payouts", Admin),
        new("Money", "Payment settings", "settings", "/admin/providers", Admin),
        new("Referrers", "Referrers", "students", "/admin/referrers", Admin),
        new("AI settings", "AI settings", "settings", "/admin/ai", Admin),
        new("Audit log", "Audit log", "approval", "/admin/audit", Admin),

        new("Dashboard", "Dashboard", "dashboard", "/referrer", "Referrer"),

        // Organization owners and managers; a manager sees what their permissions cover.
        new("Dashboard", "Dashboard", "dashboard", "/organization/dashboard", OrganizationStaff, ["/organization/teachers"]),
        new("People", "People", "students", "/organization/people", OrganizationStaff),
        new("Groups", "Groups", "groups", "/organization/groups", OrganizationStaff),
        new("Money", "Earnings", "payments", "/organization/earnings", OrganizationStaff),
        new("Money", "Payslips", "report", "/organization/payslips", OrganizationStaff),
        new("Announcements", "Announcements", "announcement", "/organization/announcements", OrganizationStaff),
        // A manager who cannot publish still reads what is sent to everyone.
        new("Announcements", "Organization notices", "announcement", "/organization-notices", "OrganizationManager"),

        new("Home", "Home", "dashboard", "/student/dashboard", Student),
        new("Home", "Home", "dashboard", "/parent/dashboard", Parent, ["/parent/children", "/parent/links"]),

        new("Workspace", "Dashboard", "dashboard", "/teacher/dashboard", Teacher, ["/teacher/assessments"]),
        new("Workspace", "Dashboard", "dashboard", "/assistant/dashboard", Assistant),

        new("Groups", "Teaching groups", "groups", "/groups", Staff, ["/join"]),
        new("Groups", "Subjects", "materials", "/subjects", Teacher),
        new("Groups", "Terms", "calendar", "/terms", Teacher),

        new("Members", "Students", "students", "/students", Teacher),
        new("Members", "Staff", "students", "/staff", Teacher),
        new("Members", "Parents", "students", "/parents", Teacher),
        new("Members", "Parent links", "approval", "/parents/links", Teacher),
        new("Members", "Message teacher, students and parents", "message", "/conversations/new", Assistant),

        new("Grades", "Gradebook", "grades", "/teacher/gradebook", Teacher),
        new("Grades", "Grade review and publication", "announcement", "/teacher/grade-publication", Teacher),
        new("Grades", "Grade revisions", "approval", "/teacher/grade-revisions", Teacher),
        new("Grades", "Academic reports", "report", "/reports/academic", Teacher, FullPageLoad: true),
        new("Grades", "Report generator", "report", "/reports/monthly", Teacher, FullPageLoad: true),

        // Assistants share these with the teacher for the groups they assist.
        new("Assessments", "Homework", "homework", "/assignments", Staff),
        new("Assessments", "Quizzes", "quiz", "/quizzes", Staff, ["/attempts"]),

        new("Attendance", "Attendance", "attendance", "/attendance", Staff),
        new("Attendance", "Attendance summary", "report", "/attendance/summary", Staff),

        new("Lessons and materials", "Learning materials", "materials", "/lessons", Staff),
        new("Lessons and materials", "Schedule sessions", "calendar", "/sessions", Teacher),

        new("Earnings", "Earnings", "payments", "/teacher/earnings", Teacher),
        new("Earnings", "Payslips", "report", "/teacher/payslips", Teacher),

        new("Training", "Training", "materials", "/training", Staff),

        new("My learning", "Groups and materials", "materials", "/student/groups", Student,
            ["/groups", "/join", "/student/lessons"]),
        new("My learning", "Homework", "homework", "/student/homework", Student),
        new("My learning", "Quizzes", "quiz", "/student/quizzes", Student, ["/student/attempts"]),
        new("My learning", "Grades", "grades", "/student/performance", Student),
        new("My learning", "Attendance", "attendance", "/attendance/summary", Student),
        new("My learning", "Reports", "report", "/student/reports", Student),

        new("Follow-up", "Attendance", "attendance", "/parent/attendance", Parent),
        new("Follow-up", "Homework", "homework", "/parent/homework", Parent),
        new("Follow-up", "Quizzes", "quiz", "/parent/quizzes", Parent),
        new("Follow-up", "Exercises", "homework", "/parent/exercises", Parent),
        new("Follow-up", "Payments", "payments", "/parent/payments", Parent),
        new("Follow-up", "Reports", "report", "/parent/reports", Parent, ["/family/reports"]),

        new("Communication", "Teachers and assistants", "students", "/parent/teachers", Parent),
        new("Communication", "Messages", "message", "/conversations", Family),
        new("Communication", "Complaints", "report", "/complaints", Family),
        new("Communication", "Organization notices", "announcement", "/organization-notices", Family),

        new(ChatMenu, "Organization notices", "announcement", "/organization-notices", Staff),
        new(ChatMenu, "Messages", "message", "/conversations", Staff),
        new(ChatMenu, "Complaints", "report", "/complaints", Teacher),
        new(ChatMenu, "Announcements", "announcement", "/announcements", Teacher),

        new(AccountMenu, "Notification settings", "notification", "/notification-preferences", Everyone),
        new(AccountMenu, "Workspace settings", "settings", "/settings", Teacher),
        new(AccountMenu, "Users and permissions", "students", "/users", Teacher),
        new(AccountMenu, "Messaging limits", "message", "/messaging-limits", Teacher),
        new(AccountMenu, "Google Forms", "quiz", "/settings/google-forms", Teacher, FullPageLoad: true),
        new(AccountMenu, "Workspace history", "approval", "/audit", Teacher),
        new(AccountMenu, "Archived records", "report", "/archive", Teacher),
        new(AccountMenu, "Organization settings", "settings", "/organization/settings", OrganizationStaff),
    ];

    /// <summary>The entries of a user. <paramref name="organization"/> is their place in an
    /// organization; without it, independent accounts see exactly their own entries.</summary>
    public static IEnumerable<PortalNavigationItem> ForUser(
        ClaimsPrincipal user, OrganizationContext? organization = null) =>
        Items.Where(item => item.Roles.Split(',').Any(user.IsInRole) &&
                            Shows(item, organization ?? OrganizationContext.None));

    private static bool Shows(PortalNavigationItem item, OrganizationContext organization) => item.Route switch
    {
        // An organization's teacher is paid by payslip, and sees what their
        // groups earned only when the organization shows it.
        "/teacher/earnings" => !organization.IsTeacher || organization.MaySeeEarnings,
        "/teacher/payslips" => organization.IsTeacher,
        // Money managers use it for the earnings switch.
        "/organization/people" => organization.CanManagePeople || organization.CanManageMoney,
        "/organization/groups" => organization.CanManageGroups || organization.CanManageMoney,
        "/organization/earnings" or "/organization/payslips" => organization.CanManageMoney,
        "/organization/announcements" => organization.CanSendAnnouncements,
        "/organization/settings" => organization.Kind == OrganizationMemberKind.Owner,
        "/organization-notices" => organization.HasNotices,
        _ => true
    };

    /// <summary>The open entry for the current page: the longest matching route or prefix.</summary>
    public static PortalNavigationItem? ActiveItem(ClaimsPrincipal user, string relativePath) =>
        ActiveItem(ForUser(user), relativePath);

    public static PortalNavigationItem? ActiveItem(IEnumerable<PortalNavigationItem> items, string relativePath)
    {
        var path = "/" + relativePath.Split('?', '#')[0].Trim('/');
        PortalNavigationItem? best = null;
        var length = -1;

        foreach (var item in items)
        foreach (var prefix in (item.Also ?? []).Prepend(item.Route))
        {
            var matches = path.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                          // "/admin" is a page of its own and also the start of every admin address.
                          (prefix != "/admin" && path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase));
            if (matches && prefix.Length > length)
            {
                best = item;
                length = prefix.Length;
            }
        }

        return best;
    }

    public static string DashboardFor(ClaimsPrincipal user)
    {
        if (user.IsInRole("Admin")) return "/admin";
        if (user.IsInRole("Teacher")) return "/teacher/dashboard";
        if (user.IsInRole("Assistant")) return "/assistant/dashboard";
        if (user.IsInRole("Student")) return "/student/dashboard";
        if (user.IsInRole("Parent")) return "/parent/dashboard";
        if (user.IsInRole("Referrer")) return "/referrer";
        if (user.IsInRole("Organization") || user.IsInRole("OrganizationManager")) return "/organization/dashboard";
        return "/account/login";
    }
}

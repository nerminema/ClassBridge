using System.Security.Cryptography;
using System.Text;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services.Ai;

// Learns a teacher's daily and weekly routine from what they open and ask,
// and turns the strongest habits into one-click shortcuts.
public sealed class TeacherActivityService(IDbContextFactory<ApplicationDbContext> contextFactory)
{
    private const int ShortcutCount = 6;
    private static readonly TimeSpan KeepFor = TimeSpan.FromDays(90);
    private static readonly TimeSpan LookBack = TimeSpan.FromDays(60);

    private sealed record Section(string Route, string Icon, string Label, string Prompt);

    // Longest routes first, so "/attendance/summary" wins over "/attendance".
    private static readonly Section[] Sections =
    [
        new("/attendance/summary", "report", "Attendance summary",
            "Give me this month's attendance summary and name the students below the attendance threshold."),
        new("/attendance", "attendance", "Today's attendance",
            "Which sessions do I have today, and has attendance been taken for each one?"),
        new("/teacher/gradebook", "grades", "Struggling students",
            "Using the gradebook, which students are struggling most right now, and in what?"),
        new("/assignments", "homework", "Homework to grade",
            "Which assignments have submissions waiting for grading, and how many in each?"),
        new("/quizzes", "quiz", "Quiz overview",
            "Summarize my open and upcoming quizzes."),
        new("/announcements", "announcement", "New announcement",
            "Help me write an announcement for one of my groups."),
        new("/conversations", "message", "Messages to answer",
            "Which of my conversations are waiting for my reply? Summarize each one briefly."),
        new("/sessions", "calendar", "This week's schedule",
            "What sessions do I have this week?"),
        new("/students", "students", "Student overview",
            "Give me a quick overview of my students and anyone who needs attention."),
    ];

    private static readonly AiShortcut Briefing = new()
    {
        Key = "starter:briefing",
        Icon = "dashboard",
        Label = "Daily briefing",
        Prompt = "Give me a short briefing for today: my sessions, homework waiting for grading, and messages waiting for a reply."
    };

    private static readonly string[] StarterRoutes = ["/sessions", "/assignments", "/conversations", "/attendance/summary"];

    public async Task RecordVisitAsync(string userId, string relativePath)
    {
        var path = "/" + relativePath.Split('?', '#')[0].Trim('/').ToLowerInvariant();
        var section = Sections.FirstOrDefault(s => path == s.Route || path.StartsWith(s.Route + "/"));
        if (section is null) return;

        var key = "page:" + section.Route;
        await using var context = await contextFactory.CreateDbContextAsync();

        // Moving around inside one section counts once per half hour.
        var since = DateTime.UtcNow.AddMinutes(-30);
        if (await context.TeacherActivities.AnyAsync(a => a.UserId == userId && a.Key == key && a.OccurredAtUtc > since))
            return;

        context.TeacherActivities.Add(new TeacherActivity
        {
            UserId = userId,
            Kind = "page",
            Key = key,
            Icon = section.Icon,
            Label = section.Label,
            Prompt = section.Prompt
        });
        await context.SaveChangesAsync();
    }

    public async Task RecordAskAsync(string userId, string prompt)
    {
        var text = prompt.Trim();
        if (text.Length < 8) return;
        await AddAsync(userId, "ask", "ask:" + Hash(text.ToLowerInvariant()), Shorten(text, 60), null, "message", text);
    }

    public Task RecordShortcutAsync(string userId, AiShortcut shortcut) =>
        AddAsync(userId, "shortcut", shortcut.Key, shortcut.Label, shortcut.Detail, shortcut.Icon, shortcut.Prompt);

    // A confirmed action the assistant can prepare again next time.
    public Task RecordActionAsync(string userId, string key, string label, string? detail, string icon, string prompt) =>
        AddAsync(userId, "action", key, label, detail, icon, prompt);

    private async Task AddAsync(string userId, string kind, string key, string label, string? detail, string icon,
        string prompt)
    {
        await using var context = await contextFactory.CreateDbContextAsync();
        context.TeacherActivities.Add(new TeacherActivity
        {
            UserId = userId,
            Kind = kind,
            Key = Shorten(key, 200),
            Label = Shorten(label, 120),
            Detail = detail is null ? null : Shorten(detail, 120),
            Icon = icon,
            Prompt = Shorten(prompt, 1000)
        });
        await context.SaveChangesAsync();
    }

    public async Task<List<AiShortcut>> GetShortcutsAsync(string userId, string timeZoneId)
    {
        await using var context = await contextFactory.CreateDbContextAsync();
        var now = DateTime.UtcNow;

        var expired = now - KeepFor;
        await context.TeacherActivities.Where(a => a.UserId == userId && a.OccurredAtUtc < expired).ExecuteDeleteAsync();

        var from = now - LookBack;
        var events = await context.TeacherActivities
            .Where(a => a.UserId == userId && a.OccurredAtUtc >= from)
            .OrderByDescending(a => a.OccurredAtUtc)
            .Take(2000)
            .ToListAsync();

        var localNow = WorkspaceTime.ToLocal(now, timeZoneId);
        var ranked = events
            .GroupBy(a => a.Key)
            .Select(g =>
            {
                var times = g.Select(a => WorkspaceTime.ToLocal(a.OccurredAtUtc, timeZoneId)).ToList();
                var score = g.Zip(times).Sum(pair =>
                {
                    var age = (now - pair.First.OccurredAtUtc).TotalDays;
                    var weight = Math.Exp(-age / 21);
                    if (pair.Second.DayOfWeek == localNow.DayOfWeek) weight *= 2;
                    if (Math.Abs(pair.Second.TimeOfDay.TotalHours - localNow.TimeOfDay.TotalHours) <= 2) weight *= 1.5;
                    return weight;
                });
                var latest = g.First();
                return (Score: score, Count: times.Count, Shortcut: new AiShortcut
                {
                    Key = g.Key,
                    Label = latest.Label,
                    Detail = latest.Detail,
                    Icon = latest.Icon,
                    Prompt = latest.Prompt,
                    Reason = ReasonFor(times, localNow)
                });
            })
            // A single visit is not a habit yet.
            .Where(r => r.Count >= 2)
            .OrderByDescending(r => r.Score)
            .Select(r => r.Shortcut)
            .Take(ShortcutCount)
            .ToList();

        // Starters fill the row until there is enough history.
        var starters = new List<AiShortcut> { Briefing };
        starters.AddRange(StarterRoutes.Select(route => Sections.First(s => s.Route == route)).Select(ToShortcut));
        foreach (var starter in starters)
        {
            if (ranked.Count >= 4) break;
            if (ranked.All(s => s.Key != starter.Key)) ranked.Add(starter);
        }

        return ranked;
    }

    private static AiShortcut ToShortcut(Section section) => new()
    {
        Key = "page:" + section.Route,
        Icon = section.Icon,
        Label = section.Label,
        Prompt = section.Prompt
    };

    // Kept to fixed phrases so the page can translate them.
    private static string? ReasonFor(List<DateTime> times, DateTime localNow)
    {
        var sameDay = times.Count(t => t.DayOfWeek == localNow.DayOfWeek);
        if (sameDay >= 2 && sameDay * 2 >= times.Count) return "Usually on this day";
        var recentDays = times.Where(t => t >= localNow.AddDays(-7)).Select(t => t.Date).Distinct().Count();
        if (recentDays >= 4) return "Almost every day";
        if (times.Count >= 3) return "You do this often";
        return null;
    }

    private static string Hash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    private static string Shorten(string text, int max) =>
        text.Length <= max ? text : text[..(max - 1)] + "…";
}

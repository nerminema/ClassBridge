using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace ClassBridge.Services;

public sealed record ReportOption(int Id, string Name);
public sealed record AcademicResult(int StudentId, int AssessmentId, int RecordId, string Title,
    DateTime Submitted, decimal Score, decimal Maximum, decimal? PassMark)
{
    public decimal Percent => Math.Round(Score / Maximum * 100, 1);
    public bool? Passed => PassMark.HasValue ? Percent >= PassMark.Value : null;
    public string Kind => PassMark.HasValue ? "Quiz" : "Homework";
    public string Outcome => Passed switch { true => "Passed", false => "Failed", null => "Graded" };
}

public sealed record StudentResults(int Id, string Name, string Code, List<AcademicResult> Results)
{
    public decimal? Average => Results.Count == 0 ? null : Math.Round(Results.Average(x => x.Percent), 1);
    public int Failed => Results.Count(x => x.Passed == false);
    public int Passed => Results.Count(x => x.Passed == true);
    public int Homework => Results.Count - Passed - Failed;
    public string Status => Results.Count == 0 ? "No grades" : Failed > 0 ? "Follow up" : "Graded";
}

public sealed record AcademicReport(string Workspace, string Zone, string Group, string Period,
    List<ReportOption> Groups, List<ReportOption> Students, List<StudentResults> Rows)
{
    public int Passed => Rows.Sum(x => x.Passed);
    public int Failed => Rows.Sum(x => x.Failed);
    public decimal? PassRate => Passed + Failed == 0 ? null : Math.Round(100m * Passed / (Passed + Failed), 1);
    public decimal? Average => Rows.SelectMany(x => x.Results).Average(x => (decimal?)x.Percent)
        is decimal avg ? Math.Round(avg, 1) : null;
}

public sealed partial class WorkspaceService
{
    public async Task<AcademicReport> GetAcademicReportAsync(ClaimsPrincipal user, int? groupId,
        int? studentId, DateOnly? from, DateOnly? to, CancellationToken stop = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(stop);
        var id = await GetWorkspaceIdAsync(db, user);
        if (from > to || to == DateOnly.MaxValue) throw Error(400, "Choose a valid submission date range.");
        var school = await db.Workspaces.Where(w => w.Id == id).Select(w => new { w.Name, w.TimeZoneId }).SingleAsync(stop);
        var groups = await db.Groups.Where(g => g.WorkspaceId == id && !g.IsArchived)
            .OrderBy(g => g.Name).Select(g => new ReportOption(g.Id, g.Name)).ToListAsync(stop);
        var group = groupId == null ? "All groups" : groups.SingleOrDefault(g => g.Id == groupId)?.Name
            ?? throw Error(404, "Group not found.");
        var roster = GroupAccess.ExpectedStudents(db, id, groupId);
        var students = await roster.OrderBy(s => s.FullName).ThenBy(s => s.Id)
            .Select(s => new { s.Id, s.FullName, s.StudentCode }).ToListAsync(stop);
        if (studentId.HasValue && !students.Any(s => s.Id == studentId)) throw Error(404, "Student not found.");
        if (studentId.HasValue) roster = roster.Where(s => s.Id == studentId);
        var ids = roster.Select(s => s.Id);
        var now = DateTime.UtcNow;
        var quizzes = db.QuizAttempts.Where(t => t.WorkspaceId == id && t.Quiz.WorkspaceId == id &&
            ids.Contains(t.StudentId) && t.Quiz.IsPublished && !t.Quiz.IsArchived &&
            (groupId == null || t.Quiz.GroupId == null || t.Quiz.GroupId == groupId) &&
            t.Status == AttemptStatus.Graded && t.Score != null && t.MaxScore > 0 &&
            (t.PublishedAtUtc != null || t.Quiz.AvailableUntilUtc <= now));
        var homework = db.HomeworkSubmissions.Where(t => t.WorkspaceId == id && t.Assignment.WorkspaceId == id &&
            ids.Contains(t.StudentId) && t.Assignment.IsPublished && !t.Assignment.IsArchived &&
            (groupId == null || t.Assignment.GroupId == null || t.Assignment.GroupId == groupId) &&
            t.PublishedAtUtc != null && t.Score != null && t.Assignment.MaxScore > 0);
        if (from is { } start)
        {
            var lower = WorkspaceTime.ToUtc(start.ToDateTime(TimeOnly.MinValue), school.TimeZoneId);
            quizzes = quizzes.Where(t => (t.SubmittedAtUtc ?? t.StartedAtUtc) >= lower);
            homework = homework.Where(t => t.SubmittedAtUtc >= lower);
        }
        if (to is { } end)
        {
            var upper = WorkspaceTime.ToUtc(end.AddDays(1).ToDateTime(TimeOnly.MinValue), school.TimeZoneId);
            quizzes = quizzes.Where(t => (t.SubmittedAtUtc ?? t.StartedAtUtc) < upper);
            homework = homework.Where(t => t.SubmittedAtUtc < upper);
        }
        var attempts = await quizzes.Select(t => new AcademicResult(t.StudentId, t.QuizId, t.Id, t.Quiz.Title,
            t.SubmittedAtUtc ?? t.StartedAtUtc, t.Score!.Value, t.MaxScore, t.PassingPercent)).ToListAsync(stop);
        var submissions = await homework.Select(t => new AcademicResult(t.StudentId, t.AssignmentId, t.Id, t.Assignment.Title,
            t.SubmittedAtUtc, t.Score!.Value, t.Assignment.MaxScore, null)).ToListAsync(stop);
        var byStudent = attempts.GroupBy(t => (t.StudentId, t.AssessmentId))
            .Select(g => g.OrderByDescending(t => t.Score / t.Maximum).ThenBy(t => t.RecordId).First())
            .Concat(submissions).OrderByDescending(t => t.Submitted).ToLookup(t => t.StudentId);
        var rows = students.Where(s => studentId == null || s.Id == studentId)
            .Select(s => new StudentResults(s.Id, s.FullName, s.StudentCode, byStudent[s.Id].ToList()))
            .OrderByDescending(x => x.Failed).ThenBy(x => x.Average == null).ThenBy(x => x.Average).ToList();
        string period = from == null && to == null ? "All dates" :
            $"{from?.ToString("yyyy-MM-dd") ?? "Beginning"} – {to?.ToString("yyyy-MM-dd") ?? "Latest"}";
        return new(school.Name, school.TimeZoneId, group, period, groups,
            students.Select(s => new ReportOption(s.Id, string.IsNullOrWhiteSpace(s.StudentCode)
                ? s.FullName : $"{s.FullName} · {s.StudentCode}")).ToList(), rows);
    }
}

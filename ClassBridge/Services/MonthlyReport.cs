using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public sealed record MonthlySummary(string School, string Zone, DateOnly Month, StudentResults Student,
    int Present, int Late, int Absent, int Excused, int Threshold, string Note)
{
    // Null for a whole calendar month; otherwise the last day of a day, week or custom report.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? End { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string Label => ReportPeriod.Label(Month, End);

    public int Counted => Present + Late + Absent;
    public decimal? Rate => Counted == 0 ? null : Math.Round((Present + Late) * 100m / Counted, 1);
    public bool Low => Counted >= AttendanceLimits.MinSessionsForAlert && (Present + Late) * 100m < Threshold * Counted;
}

public sealed record MonthlyPreview(MonthlySummary Report, string? Recipient, string Token, bool Published);
public sealed record MonthlyReceipt(int WorkspaceId, string ParentId, int Id, string? ChildId = null, string? Month = null);
public sealed record PublishedReport(int Id, DateTime PublishedUtc, MonthlySummary Report);

public sealed partial class WorkspaceService
{
    public async Task<(DateOnly Month, List<ReportOption> Students)> MonthlyOptionsAsync(ClaimsPrincipal user)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var id = await GetWorkspaceIdAsync(db, user);
        var zone = await db.Workspaces.Where(w => w.Id == id).Select(w => w.TimeZoneId).SingleAsync();
        var now = WorkspaceTime.ToLocal(DateTime.UtcNow, zone);
        var students = await db.Students.Where(s => s.WorkspaceId == id && !s.IsArchived)
            .OrderBy(s => s.FullName).ThenBy(s => s.Id)
            .Select(s => new ReportOption(s.Id, s.FullName + " · " + s.StudentCode)).ToListAsync();
        return (new DateOnly(now.Year, now.Month, 1), students);
    }

    public async Task<MonthlyPreview> PreviewMonthlyAsync(ClaimsPrincipal user, int studentId, DateOnly month, DateOnly? end = null)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var workspace = await GetWorkspaceIdAsync(db, user);
        return (await PrepareMonthlyAsync(db, user, workspace, studentId, month, end)).Preview;
    }

    private async Task<(MonthlyPreview Preview, MonthlyPublication Publication)> PrepareMonthlyAsync(
        ApplicationDbContext db, ClaimsPrincipal user, int workspace, int studentId, DateOnly month, DateOnly? lastDay = null)
    {
        if (month.Year is < 1900 or > 9998) throw Error(400, "Choose a valid period.");
        if (lastDay is null && month.Day != 1) throw Error(400, "Choose a valid month.");
        if (lastDay is { } last && (last < month || last.Year > 9998 || last.DayNumber - month.DayNumber >= ReportPeriod.MaxDays))
            throw Error(400, $"Choose a period of at most {ReportPeriod.MaxDays} days, ending after it starts.");
        var next = lastDay is { } e ? e.AddDays(1) : month.AddMonths(1);
        var student = await db.Students.Where(s => s.Id == studentId && s.WorkspaceId == workspace && !s.IsArchived)
            .Select(s => new { s.UserId, s.Workspace.AttendanceThreshold, s.Workspace.TimeZoneId }).SingleOrDefaultAsync()
            ?? throw Error(404, "Student not found.");
        var grades = await GetAcademicReportAsync(user, null, studentId, month, next.AddDays(-1));
        var start = WorkspaceTime.ToUtc(month.ToDateTime(TimeOnly.MinValue), student.TimeZoneId);
        var end = WorkspaceTime.ToUtc(next.ToDateTime(TimeOnly.MinValue), student.TimeZoneId);
        var attendance = await (from r in db.AttendanceRecords
                                join s in db.ClassSessions on r.SessionId equals s.Id
                                where r.WorkspaceId == workspace && s.WorkspaceId == workspace && r.StudentId == studentId &&
                                    s.Status != SessionStatus.Cancelled && s.StartsAtUtc >= start && s.StartsAtUtc < end
                                select r.Status).ToListAsync();
        var recipient = await (from child in db.Users
                               join parent in db.Users on child.ParentUserId equals parent.Id
                               where child.Id == student.UserId && child.ParentLinkStatus == ParentLinks.Confirmed &&
                                   !child.IsDisabled && !parent.IsDisabled &&
                                   (from ur in db.UserRoles join role in db.Roles on ur.RoleId equals role.Id
                                    where role.Name == AppRoles.Parent select ur.UserId).Contains(parent.Id)
                               select new { parent.Id, parent.FullName }).SingleOrDefaultAsync();
        var previous = recipient == null ? null : await db.MonthlyPublications.SingleOrDefaultAsync(p =>
            p.WorkspaceId == workspace && p.StudentId == studentId && p.Month == month && p.ParentId == recipient.Id);
        var publication = previous ?? new MonthlyPublication { WorkspaceId = workspace, StudentId = studentId,
            Month = month, ParentId = recipient?.Id ?? "" };
        var note = previous != null && previous.ChildId == student.UserId ? Read(previous).Report.Note : "";
        var result = grades.Rows.Single();
        result.Results.Sort((a, b) =>
        {
            var date = b.Submitted.CompareTo(a.Submitted);
            if (date != 0) return date;
            var kind = string.CompareOrdinal(a.Kind, b.Kind);
            return kind != 0 ? kind : a.RecordId.CompareTo(b.RecordId);
        });
        var summary = new MonthlySummary(grades.Workspace, grades.Zone, month, result,
            attendance.Count(a => a == AttendanceStatus.Present), attendance.Count(a => a == AttendanceStatus.Late),
            attendance.Count(a => a == AttendanceStatus.Absent), attendance.Count(a => a == AttendanceStatus.Excused),
            student.AttendanceThreshold, note) { End = lastDay };
        publication.ChildId = student.UserId ?? "";
        var token = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            { workspace, student.UserId, recipient, publication.Revision, summary })));
        var name = recipient == null ? null : string.IsNullOrWhiteSpace(recipient.FullName) ? "Confirmed parent" : recipient.FullName;
        return (new MonthlyPreview(summary, name, token, previous != null), publication);
    }

    public async Task<MonthlyReceipt> PublishMonthlyAsync(ClaimsPrincipal user, int studentId, DateOnly month,
        string token, string? note, DateOnly? end = null)
    {
        note = note?.Trim() ?? "";
        if (note.Length > 1500) throw Error(400, "The teacher note must fit within 1,500 characters.");
        await using var db = await contextFactory.CreateDbContextAsync();
        var id = await GetWorkspaceIdAsync(db, user);
        var (preview, item) = await PrepareMonthlyAsync(db, user, id, studentId, month, end);
        const string refresh = "The report or recipient changed. Refresh the preview before publishing.";
        if (preview.Recipient == null || token != preview.Token) throw Error(409, refresh);
        var snapshot = JsonSerializer.Serialize(preview.Report with { Note = note });
        if (snapshot == item.Snapshot) throw Error(409, "This version is already published.");
        item.Snapshot = snapshot;
        item.Revision = Guid.NewGuid();
        item.PublishedUtc = DateTime.UtcNow;
        if (item.Id == 0) db.MonthlyPublications.Add(item);
        WorkspaceAudit.Add(db, id, user, "report.publish", "Student", Id(studentId), preview.Report.Student.Name,
            $"Report {preview.Report.Label}");
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { throw Error(409, refresh); }
        catch (DbUpdateException ex) when (ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
        { throw Error(409, refresh); }
        return new(id, item.ParentId, item.Id, item.ChildId, preview.Report.Label);
    }

    public async Task<List<PublishedReport>> ParentPublicationsAsync(ClaimsPrincipal user, int? reportId)
    {
        var parent = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (user.Identity?.IsAuthenticated != true || !user.IsInRole(AppRoles.Parent) || string.IsNullOrEmpty(parent))
            throw Error(403, "Parent access required.");
        await using var db = await contextFactory.CreateDbContextAsync();
        var query = from p in db.MonthlyPublications.AsNoTracking()
                    join s in db.Students on p.StudentId equals s.Id
                    join child in db.Users on p.ChildId equals child.Id
                    join owner in db.Users on p.ParentId equals owner.Id
                    where p.ParentId == parent && !owner.IsDisabled && !child.IsDisabled && !s.IsArchived &&
                        s.WorkspaceId == p.WorkspaceId && s.Workspace.IsActive && s.UserId == child.Id &&
                        child.ParentUserId == parent && child.ParentLinkStatus == ParentLinks.Confirmed
                    select p;
        if (reportId.HasValue) query = query.Where(p => p.Id == reportId);
        var list = await query.OrderByDescending(p => p.Month).ThenByDescending(p => p.PublishedUtc).ToListAsync();
        if (reportId.HasValue && list.Count == 0) throw Error(404, "Report not found.");
        return list.Select(Read).ToList();
    }

    private static PublishedReport Read(MonthlyPublication item) =>
        new(item.Id, item.PublishedUtc, JsonSerializer.Deserialize<MonthlySummary>(item.Snapshot)!);
}

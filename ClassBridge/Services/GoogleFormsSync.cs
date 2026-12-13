using ClassBridge.Client.Contracts;
using ClassBridge.Client.Pages;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;

namespace ClassBridge.Services;

internal sealed class GoogleFormsSync(
    IDbContextFactory<ApplicationDbContext> factory, FormsReader legacyReader, TeacherGoogle google,
    IConfiguration configuration, ILogger<GoogleFormsSync> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        do
        {
            try { await Poll(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception error)
            {
                log.LogWarning("Cannot load Forms assignments ({Type}). Retrying next cycle.", error.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }

    internal async Task Poll(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var jobs = await db.Assignments.AsNoTracking()
            .Where(a => a.GoogleFormId != null && a.GoogleTeacherId != null && a.IsPublished && !a.IsArchived &&
                a.Workspace.IsActive && a.Workspace.OwnerUserId == a.GoogleTeacherId &&
                a.Workspace.Members.Any(m => m.UserId == a.GoogleTeacherId && m.IsActive))
            .Select(a => new { a.Id, a.GoogleFormId, a.GoogleTeacherId }).ToListAsync(ct);
        var connections = new Dictionary<string, (FormsReader Reader, Guid Version)>();
        foreach (var job in jobs)
            await Run(job.Id, job.GoogleFormId!, job.GoogleTeacherId);
        foreach (var entry in configuration.GetSection("GoogleForms:Assignments").GetChildren())
            if (int.TryParse(entry.Key, out var id) && id > 0 && entry.Value is string value)
                await Run(id, value, null);

        async Task Run(int id, string formId, string? teacher)
        {
            if (!Regex.IsMatch(formId, @"\A[A-Za-z0-9_-]{1,256}\z")) return;
            try
            {
                if (teacher == null)
                    await Sync(id, formId, legacyReader, null, null, ct);
                else
                {
                    if (!connections.TryGetValue(teacher, out var link))
                        connections[teacher] = link = await google.Open(teacher, ct);
                    await Sync(id, formId, link.Reader, teacher, link.Version, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                log.LogWarning("Google Forms assignment {Id} failed ({Type}, HTTP {Status}). Retrying next cycle.",
                    id, error.GetType().Name, (error as HttpRequestException)?.StatusCode);
            }
        }
    }

    private async Task Sync(int id, string formId, FormsReader reader, string? teacher, Guid? version, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var assignment = await db.Assignments.AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == id && a.IsPublished && !a.IsArchived, ct);
        if (assignment is null || assignment.GoogleTeacherId != teacher ||
            (teacher != null && assignment.GoogleFormId != formId)) return;

        var form = await reader.GetForm(formId, ct);
        if (form.Settings?.EmailCollectionType != "VERIFIED" ||
            !FormsReader.Matches(AssignmentGoogleForm.Split(assignment.Instructions).Url, form.ResponderUri))
        {
            log.LogWarning("Assignment {Id} needs verified email collection and the matching full responder link.", id);
            return;
        }

        var responses = await reader.Responses(formId, ct);
        int changed = 0, skipped = 0;
        var eligible = responses.Where(r => !string.IsNullOrWhiteSpace(r.RespondentEmail) &&
            !string.IsNullOrWhiteSpace(r.ResponseId) &&
            r.LastSubmittedTime.UtcDateTime >= assignment.CreatedAtUtc &&
            (r.LastSubmittedTime.UtcDateTime <= assignment.DueAtUtc || assignment.AllowLateSubmissions))
            .GroupBy(r => r.RespondentEmail!.Trim(), StringComparer.OrdinalIgnoreCase);

        foreach (var group in eligible)
        {
            // Do not choose a grade arbitrarily when a student sent multiple responses.
            if (group.Count() != 1) { skipped += group.Count(); continue; }
            var response = group.First();
            try
            {
                var (text, score) = FormsReader.Convert(form, response, assignment.MaxScore);
                if (score is decimal earned && response.LastSubmittedTime.UtcDateTime > assignment.DueAtUtc)
                    score = Math.Min(earned, Math.Round(assignment.MaxScore * (100 - assignment.LatePenaltyPercent) / 100, 2));
                var result = await Save(assignment, group.Key.ToUpperInvariant(), formId + ":" + response.ResponseId,
                    response.LastSubmittedTime.UtcDateTime, text, score, version, ct);
                if (result > 0) changed++;
                if (result < 0) skipped++;
            }
            catch (InvalidDataException) { skipped++; }
            catch (DbUpdateException) { skipped++; }
        }
        log.LogInformation("Google Forms assignment {Id}: {Changed} updated, {Skipped} skipped.",
            id, changed, skipped + responses.Count - eligible.Sum(g => g.Count()));
    }

    private async Task<int> Save(Assignment source, string email, string key, DateTime submitted,
        string text, decimal? score, Guid? version, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var a = await db.Assignments.SingleOrDefaultAsync(x => x.Id == source.Id, ct);
        if (a is null || a.IsArchived || !a.IsPublished || a.Instructions != source.Instructions ||
            a.DueAtUtc != source.DueAtUtc || a.LatePenaltyPercent != source.LatePenaltyPercent ||
            a.MaxScore != source.MaxScore || a.GroupId != source.GroupId || a.WorkspaceId != source.WorkspaceId ||
            (submitted > a.DueAtUtc && !a.AllowLateSubmissions)) return -1;

        if (a.GoogleTeacherId != source.GoogleTeacherId || a.GoogleFormId != source.GoogleFormId) return -1;
        if (a.GoogleTeacherId != null &&
            (!await db.TeacherGoogleConnections.AnyAsync(c => c.TeacherId == a.GoogleTeacherId &&
                c.Version == version && !c.Teacher.IsDisabled, ct) ||
             !await db.Workspaces.AnyAsync(w => w.Id == a.WorkspaceId && w.IsActive &&
                w.OwnerUserId == a.GoogleTeacherId && w.Members.Any(m => m.UserId == a.GoogleTeacherId && m.IsActive), ct)))
            return -1;

        var students = await (from s in db.Students
                              join u in db.Users on s.UserId equals u.Id
                              where s.WorkspaceId == a.WorkspaceId && !s.IsArchived && !u.IsDisabled &&
                                    u.NormalizedEmail == email
                              select new { s.Id, u.Email, UserKey = s.UserId })
                              .Take(2).ToListAsync(ct);
        if (students.Count != 1 || !string.Equals(students[0].Email, email, StringComparison.OrdinalIgnoreCase))
            return -1;
        var student = students[0];
        if (a.GroupId is int gid && !await db.GroupMembers.AnyAsync(m =>
            m.GroupId == gid && m.Group.WorkspaceId == a.WorkspaceId && m.UserId == student.UserKey &&
            m.Role == GroupRole.Student && m.Status == GroupMemberStatus.Active &&
            m.PaidUntilUtc > DateTime.UtcNow && !m.Group.IsArchived && m.Group.SuspendedAtUtc == null, ct))
            return -1;

        var row = await db.HomeworkSubmissions.SingleOrDefaultAsync(x =>
            x.AssignmentId == a.Id && x.StudentId == student.Id, ct);
        if (row is null)
        {
            row = new HomeworkSubmission { WorkspaceId = a.WorkspaceId, AssignmentId = a.Id,
                StudentId = student.Id, GoogleResponseKey = key };
            db.HomeworkSubmissions.Add(row);
        }
        else
        {
            if (row.GoogleResponseKey != key || row.PublishedAtUtc != null || row.TeacherFeedback != null ||
                row.SubmittedAtUtc > submitted || (row.Score != null && score == null)) return -1;
            if (row.SubmittedAtUtc == submitted && row.ResponseText == text && row.Score == score) return 0;
            row.UpdatedAtUtc = DateTime.UtcNow;
        }

        row.SubmittedAtUtc = submitted;
        row.ResponseText = text;
        row.Score = score;
        row.GradedAtUtc = score.HasValue ? DateTime.UtcNow : null;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return 1;
    }
}


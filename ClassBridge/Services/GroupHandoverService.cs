using System.Data;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// Gives a group to another teacher of the same organization: the group and
// all its work move into the new teacher's workspace, in one transaction.
// What belongs to the old teacher rather than to the group (private messages,
// complaints, monthly publications, work for every student) stays.
public sealed class GroupHandoverService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    QuizRecordingFiles recordings,
    NotificationService notifications,
    ILogger<GroupHandoverService> logger)
{
    // Every table with a WorkspaceId is named in one of these two lists, so a
    // new one can't be forgotten: the organization test fails on it.
    public static readonly IReadOnlyList<Type> Moves =
    [
        typeof(Group), typeof(ClassSession), typeof(AttendanceRecord), typeof(Lesson),
        typeof(LessonMaterial), typeof(QuestionBankItem), typeof(Assignment),
        typeof(AssignmentMaterial), typeof(HomeworkSubmission), typeof(HomeworkSubmissionFile),
        typeof(Quiz), typeof(QuizQuestion), typeof(QuizAttempt), typeof(Ebook), typeof(EbookAttempt),
        typeof(GradeRevision), typeof(Announcement), typeof(LessonWatch)
    ];

    public static readonly IReadOnlyList<Type> Stays =
    [
        typeof(Student), typeof(WorkspaceMember), typeof(Subject), typeof(AcademicTerm),
        typeof(Conversation), typeof(Complaint), typeof(MessagingLimit), typeof(MonthlyPublication),
        typeof(StaffChat), typeof(Notification), typeof(NotificationDelivery),
        typeof(WorkspaceAuditEntry)
    ];

    // A camera recording can still be arriving just after a quiz ends.
    private static readonly TimeSpan RecordingTail = TimeSpan.FromMinutes(2);

    private sealed record Moved(
        string GroupName, string OldTeacherId, string NewTeacherId, string NewTeacherName,
        int FromWorkspaceId, int ToWorkspaceId);

    // The caller has resolved the organization with the Groups permission.
    public async Task MoveAsync(
        ClaimsPrincipal actor, OrganizationScope scope, int groupId, string? teacherUserId)
    {
        await using var db = await contextFactory.CreateDbContextAsync();

        // Copying large files inside the database can take a while.
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));

        // The camera recordings copied so far, to undo or to tidy away.
        var copied = new List<(int From, int To, int AttemptId)>();
        Moved moved;

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            moved = await MoveAllAsync(db, actor, scope, groupId, teacherUserId, copied);
            await transaction.CommitAsync();
        }
        catch (Exception exception)
        {
            foreach (var copy in copied) recordings.TryDeleteAttempt(copy.To, copy.AttemptId);

            if (exception is not (DbUpdateException or SqlException or IOException or UnauthorizedAccessException))
                throw;

            logger.LogError(exception, "Group {GroupId} could not be given to another teacher.", groupId);
            throw Error(409, "The group could not be moved, and nothing was changed. Try again in a moment.");
        }

        foreach (var copy in copied) recordings.TryDeleteAttempt(copy.From, copy.AttemptId);

        await NotifyAsync(moved.NewTeacherId, "Group given to you",
            $"{moved.GroupName} is now yours, with its students and their work.", $"/groups/{groupId}");
        await NotifyAsync(moved.OldTeacherId, "Group moved",
            $"{moved.GroupName} was given to {moved.NewTeacherName}.", "/groups");
    }

    private async Task<Moved> MoveAllAsync(
        ApplicationDbContext db, ClaimsPrincipal actor, OrganizationScope scope, int groupId,
        string? teacherUserId, List<(int From, int To, int AttemptId)> copied)
    {
        var group = await OrganizationAccess.RequireGroupAsync(db, scope, groupId);
        var target = await OrganizationAccess.RequireTeacherAsync(db, scope, teacherUserId);
        if (group.OwnerUserId == target.UserId) throw Error(400, "This teacher already has the group.");
        if (!target.IsActive) throw Error(409, "Restore this teacher's account first.");

        var from = group.WorkspaceId;
        var to = target.WorkspaceId;
        var oldTeacherId = group.OwnerUserId;
        var now = DateTime.UtcNow;

        // ------------------------------------------------------- what moves

        var sessions = await db.ClassSessions
            .Where(s => s.WorkspaceId == from && s.GroupId == groupId).ToListAsync();
        var sessionIds = sessions.Select(s => s.Id).ToList();

        // A lesson without a group goes with the session it was taught in.
        var lessons = await db.Lessons
            .Where(l => l.WorkspaceId == from &&
                        (l.GroupId == groupId ||
                         (l.GroupId == null && l.SessionId != null && sessionIds.Contains(l.SessionId.Value))))
            .ToListAsync();
        var lessonIds = lessons.Select(l => l.Id).ToList();

        var materials = await db.LessonMaterials.Where(m => lessonIds.Contains(m.LessonId)).ToListAsync();
        var materialIds = materials.Select(m => m.Id).ToList();
        var variantFiles = await db.MaterialVariants
            .Where(v => materialIds.Contains(v.MaterialId)).Select(v => v.StoredFileName).ToListAsync();
        var bank = await db.QuestionBankItems.Where(b => lessonIds.Contains(b.LessonId)).ToListAsync();
        var bankIds = bank.Select(b => b.Id).ToList();

        var assignments = await db.Assignments
            .Where(a => a.WorkspaceId == from && a.GroupId == groupId).ToListAsync();
        var assignmentIds = assignments.Select(a => a.Id).ToList();
        var attached = await db.AssignmentMaterials
            .Where(m => assignmentIds.Contains(m.AssignmentId)).ToListAsync();
        var submissions = await db.HomeworkSubmissions
            .Where(s => assignmentIds.Contains(s.AssignmentId)).ToListAsync();
        var submissionIds = submissions.Select(s => s.Id).ToList();
        var handedIn = await db.HomeworkSubmissionFiles
            .Where(f => submissionIds.Contains(f.SubmissionId)).ToListAsync();

        var quizzes = await db.Quizzes
            .Where(q => q.WorkspaceId == from && q.GroupId == groupId).ToListAsync();
        var quizIds = quizzes.Select(q => q.Id).ToList();
        var questions = await db.QuizQuestions.Where(q => quizIds.Contains(q.QuizId)).ToListAsync();
        var attempts = await db.QuizAttempts.Where(a => quizIds.Contains(a.QuizId)).ToListAsync();
        var attemptIds = attempts.Select(a => a.Id).ToList();

        var attendance = await db.AttendanceRecords.Where(r => sessionIds.Contains(r.SessionId)).ToListAsync();
        var watches = await db.LessonWatches.Where(w => lessonIds.Contains(w.LessonId)).ToListAsync();

        var ebooks = await db.Ebooks.Where(e => materialIds.Contains(e.MaterialId)).ToListAsync();
        var ebookIds = ebooks.Select(e => e.Id).ToList();
        var pageImages = await db.EbookPages
            .Where(p => ebookIds.Contains(p.EbookId)).Select(p => p.ImageName).ToListAsync();
        var ebookAttempts = await db.EbookAttempts.Where(a => ebookIds.Contains(a.EbookId)).ToListAsync();
        var ebookAttemptIds = ebookAttempts.Select(a => a.Id).ToList();
        var uploads = await db.EbookAnswers
            .Where(a => ebookAttemptIds.Contains(a.EbookAttemptId) && a.AttachmentKey != null)
            .ToListAsync();

        var revisions = await db.GradeRevisions
            .Where(r => (r.QuizAttemptId != null && attemptIds.Contains(r.QuizAttemptId.Value)) ||
                        (r.HomeworkSubmissionId != null && submissionIds.Contains(r.HomeworkSubmissionId.Value)))
            .ToListAsync();
        var announcements = await db.Announcements
            .Where(a => a.WorkspaceId == from && a.GroupId == groupId).ToListAsync();

        // ------------------------------------------- nothing may be halfway

        DateTime Ends(QuizAttempt attempt) =>
            attempt.SubmittedAtUtc ??
            StudentWorkService.DeadlineOf(attempt.StartedAtUtc, quizzes.First(q => q.Id == attempt.QuizId)) +
            StudentWorkService.Grace;

        if (attempts.Any(a => a.Status == AttemptStatus.InProgress && now <= Ends(a)))
            throw Error(409, "A student is taking a quiz of this group right now. Try again when it ends.");

        if (attempts.Any(a => a.CameraRequired && now <= Ends(a) + RecordingTail))
            throw Error(409, "A camera quiz of this group has just ended. Try again in a few minutes.");

        if (ebooks.Any(e => e.Status == EbookStatus.Processing))
            throw Error(409, "An interactive ebook of this group is still being prepared. Try again in a few minutes.");

        // ------------------------------ links that would cross the two sides

        // A quiz question stays linked to the bank only when both move.
        var bankSet = bankIds.ToHashSet();
        foreach (var question in questions.Where(q => q.BankItemId is { } id && !bankSet.Contains(id)))
            question.BankItemId = null;
        foreach (var question in await db.QuizQuestions
                     .Where(q => q.WorkspaceId == from && q.BankItemId != null &&
                                 bankIds.Contains(q.BankItemId.Value) && !quizIds.Contains(q.QuizId))
                     .ToListAsync())
            question.BankItemId = null;

        // The same for homework done in an ebook.
        var ebookSet = ebookIds.ToHashSet();
        var assignmentSet = assignmentIds.ToHashSet();
        var strandedHomework = assignments
            .Where(a => a.EbookId is { } id && !ebookSet.Contains(id))
            .Concat(await db.Assignments
                .Where(a => a.WorkspaceId == from && a.EbookId != null && ebookIds.Contains(a.EbookId.Value) &&
                            !assignmentIds.Contains(a.Id))
                .ToListAsync())
            .ToList();
        foreach (var assignment in strandedHomework)
        {
            assignment.EbookId = null;
            assignment.EbookPages = null;
        }

        var strandedAttempts = ebookAttempts
            .Where(a => a.AssignmentId is { } id && !assignmentSet.Contains(id))
            .Concat(await db.EbookAttempts
                .Where(a => a.WorkspaceId == from && a.AssignmentId != null &&
                            assignmentIds.Contains(a.AssignmentId.Value) && !ebookIds.Contains(a.EbookId))
                .ToListAsync())
            .ToList();
        foreach (var attempt in strandedAttempts) attempt.AssignmentId = null;

        // And a lesson's link to a session.
        var sessionSet = sessionIds.ToHashSet();
        var strandedLessons = lessons
            .Where(l => l.SessionId is { } id && !sessionSet.Contains(id))
            .Concat(await db.Lessons
                .Where(l => l.WorkspaceId == from && l.SessionId != null &&
                            sessionIds.Contains(l.SessionId.Value) && !lessonIds.Contains(l.Id))
                .ToListAsync())
            .ToList();
        foreach (var lesson in strandedLessons) lesson.SessionId = null;

        // ------------------------------------------------- the group itself

        var subjectName = await db.Subjects
            .Where(s => s.Id == group.SubjectId).Select(s => s.Name).FirstOrDefaultAsync();
        var termName = await db.AcademicTerms
            .Where(t => t.Id == group.TermId).Select(t => t.Name).FirstOrDefaultAsync();

        // Subjects and terms are the teacher's own: keep the one of the same
        // name when the new teacher has it.
        group.SubjectId = await db.Subjects
            .Where(s => s.WorkspaceId == to && s.Name == subjectName)
            .OrderBy(s => s.IsArchived).Select(s => (int?)s.Id).FirstOrDefaultAsync();
        group.TermId = await db.AcademicTerms
            .Where(t => t.WorkspaceId == to && t.Name == termName)
            .OrderBy(t => t.IsArchived).Select(t => (int?)t.Id).FirstOrDefaultAsync();
        group.WorkspaceId = to;
        group.OwnerUserId = target.UserId;
        group.UpdatedAtUtc = now;

        // --------------------------------------------------------- students

        var members = await db.GroupMembers.Where(m => m.GroupId == groupId).ToListAsync();
        var current = members
            .Where(m => m.Role == GroupRole.Student && m.Status == GroupMemberStatus.Active)
            .Select(m => m.UserId)
            .ToList();
        var referenced = attendance.Select(r => r.StudentId)
            .Concat(submissions.Select(s => s.StudentId))
            .Concat(attempts.Select(a => a.StudentId))
            .Concat(ebookAttempts.Select(a => a.StudentId))
            .Concat(watches.Select(w => w.StudentId))
            .Distinct()
            .ToList();
        var oldProfiles = await db.Students
            .Where(s => s.WorkspaceId == from &&
                        (referenced.Contains(s.Id) || (s.UserId != null && current.Contains(s.UserId))))
            .ToListAsync();

        var newIds = await CopyProfilesAsync(db, group, oldProfiles, current.ToHashSet(), now);
        int Mine(int studentId) => newIds.GetValueOrDefault(studentId, studentId);

        // -------------------------------------------------------- the moves

        foreach (var session in sessions) session.WorkspaceId = to;
        foreach (var lesson in lessons) lesson.WorkspaceId = to;
        foreach (var material in materials) material.WorkspaceId = to;
        foreach (var item in bank) item.WorkspaceId = to;
        foreach (var assignment in assignments)
        {
            assignment.WorkspaceId = to;
            // The form stays in the old teacher's Google account.
            assignment.GoogleFormId = null;
            assignment.GoogleTeacherId = null;
        }
        foreach (var file in attached) file.WorkspaceId = to;
        foreach (var submission in submissions)
        {
            submission.WorkspaceId = to;
            submission.StudentId = Mine(submission.StudentId);
        }
        foreach (var file in handedIn) file.WorkspaceId = to;
        foreach (var quiz in quizzes) quiz.WorkspaceId = to;
        foreach (var question in questions) question.WorkspaceId = to;
        foreach (var attempt in attempts)
        {
            attempt.WorkspaceId = to;
            attempt.StudentId = Mine(attempt.StudentId);
        }
        foreach (var record in attendance)
        {
            record.WorkspaceId = to;
            record.StudentId = Mine(record.StudentId);
        }
        foreach (var watch in watches)
        {
            watch.WorkspaceId = to;
            watch.StudentId = Mine(watch.StudentId);
        }
        foreach (var ebook in ebooks) ebook.WorkspaceId = to;
        foreach (var attempt in ebookAttempts)
        {
            attempt.WorkspaceId = to;
            attempt.StudentId = Mine(attempt.StudentId);
        }
        foreach (var revision in revisions) revision.WorkspaceId = to;
        foreach (var announcement in announcements) announcement.WorkspaceId = to;

        // An answer's photo or PDF is named by its whole key.
        var uploadNames = uploads.Select(a => Path.GetFileName(a.AttachmentKey!)).ToList();
        foreach (var answer in uploads)
            answer.AttachmentKey = DbFileStore.Key(DbFileStore.EbooksArea, to, Path.GetFileName(answer.AttachmentKey!));

        // ------------------------------------------ staff, money, the links

        var oldTeacherName = await NameOfAsync(db, oldTeacherId) ?? "the previous teacher";

        // Assistants help one teacher at a time, so they don't come along.
        foreach (var member in members.Where(m => m.Role == GroupRole.Assistant &&
                                                  m.Status != GroupMemberStatus.Removed))
        {
            member.Status = GroupMemberStatus.Removed;
            member.LeftAtUtc = now;
            WorkspaceAudit.Add(db, from, actor, "staff.unassign", "Member",
                member.UserId, await NameOfAsync(db, member.UserId), group.Name);
        }

        db.GroupMembers.RemoveRange(
            members.Where(m => m.Role == GroupRole.Teacher && m.UserId != target.UserId));
        var teacherRow = members.FirstOrDefault(m => m.UserId == target.UserId);
        if (teacherRow is null)
        {
            db.GroupMembers.Add(new GroupMember
            {
                GroupId = groupId,
                UserId = target.UserId,
                Role = GroupRole.Teacher,
                Status = GroupMemberStatus.Active,
                JoinedAtUtc = now
            });
        }
        else
        {
            teacherRow.Role = GroupRole.Teacher;
            teacherRow.Status = GroupMemberStatus.Active;
        }

        await GroupService.CloseRequestsAsync(db, groupId, PriceRequestStatus.Cancelled, now);

        await CopyParentsAsync(db, from, to, oldProfiles, now);

        WorkspaceAudit.Add(db, from, actor, "group.handover", "Group",
            groupId.ToString(), group.Name, $"Given to {target.FullName}");
        WorkspaceAudit.Add(db, to, actor, "group.handover", "Group",
            groupId.ToString(), group.Name, $"Taken over from {oldTeacherName}");
        OrganizationAudit.Add(db, scope.OrganizationId, actor, "group.teacher", "Group",
            groupId.ToString(), group.Name, $"{oldTeacherName} → {target.FullName}");

        await db.SaveChangesAsync();

        // What was paid until now was earned by the teacher who taught then.
        await db.GroupPayments
            .Where(p => p.GroupId == groupId && p.TeacherUserId == null)
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.TeacherUserId, oldTeacherId));

        await ArchiveLeftBehindAsync(db, from, oldProfiles, now);

        // ------------------------------------------------------------ files

        // The rows are saved, so what still names the old workspace stays.
        await MoveFilesAsync(db, DbFileStore.MaterialsArea, from, to,
            materials.Select(m => m.StoredFileName).Concat(variantFiles),
            db.LessonMaterials.Where(m => m.WorkspaceId == from).Select(m => m.StoredFileName)
                .Union(db.MaterialVariants.Where(v => v.Material.WorkspaceId == from).Select(v => v.StoredFileName)));
        await MoveFilesAsync(db, DbFileStore.AssignmentsArea, from, to,
            attached.Select(f => f.StoredFileName),
            db.AssignmentMaterials.Where(f => f.WorkspaceId == from).Select(f => f.StoredFileName));
        await MoveFilesAsync(db, DbFileStore.HomeworkArea, from, to,
            handedIn.Select(f => f.StoredFileName),
            db.HomeworkSubmissionFiles.Where(f => f.WorkspaceId == from).Select(f => f.StoredFileName));
        await MoveFilesAsync(db, DbFileStore.EbooksArea, from, to,
            pageImages.Concat(uploadNames),
            db.EbookPages.Where(p => p.Ebook.WorkspaceId == from).Select(p => p.ImageName));

        // Camera recordings are on disk: copied now, the old ones removed
        // once the move is saved.
        foreach (var attemptId in await db.QuizRecordings
                     .Where(r => attemptIds.Contains(r.AttemptId))
                     .Select(r => r.AttemptId).Distinct().ToListAsync())
        {
            copied.Add((from, to, attemptId));
            recordings.CopyAttempt(from, to, attemptId);
        }

        return new Moved(group.Name, oldTeacherId, target.UserId, target.FullName, from, to);
    }

    // A profile in the new workspace for every student whose work moves or who
    // is in the group. Returns old id → new id.
    private static async Task<Dictionary<int, int>> CopyProfilesAsync(
        ApplicationDbContext db, Group group, List<Student> sources, HashSet<string> current, DateTime now)
    {
        var to = group.WorkspaceId;
        var existing = await db.Students.Where(s => s.WorkspaceId == to).ToListAsync();
        var memberships = await db.WorkspaceMembers.Where(m => m.WorkspaceId == to).ToListAsync();
        var codes = existing.Select(s => s.StudentCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var taken = new HashSet<int>();
        var map = new Dictionary<int, int>();

        // Accounts first: theirs is the surer match.
        foreach (var source in sources.OrderBy(s => s.UserId == null).ThenBy(s => s.Id))
        {
            var active = source.UserId != null && current.Contains(source.UserId);

            if (source.UserId is { } userId)
            {
                var membership = memberships.FirstOrDefault(m => m.UserId == userId);
                if (membership is null)
                {
                    membership = new WorkspaceMember { WorkspaceId = to, UserId = userId, JoinedAtUtc = now };
                    db.WorkspaceMembers.Add(membership);
                    memberships.Add(membership);
                }
                else if (active)
                {
                    membership.IsActive = true;
                }
            }

            var profile = existing.FirstOrDefault(s =>
                              !taken.Contains(s.Id) && source.UserId != null && s.UserId == source.UserId) ??
                          (string.IsNullOrEmpty(source.Email)
                              ? null
                              : existing.FirstOrDefault(s =>
                                  !taken.Contains(s.Id) && s.UserId == null && !s.IsArchived &&
                                  string.Equals(s.Email, source.Email, StringComparison.OrdinalIgnoreCase)));

            if (profile is null)
            {
                profile = new Student
                {
                    WorkspaceId = to,
                    // The student keeps their code unless someone has it.
                    StudentCode = codes.Contains(source.StudentCode)
                        ? await GroupJoinService.NewStudentCodeAsync(db, group)
                        : source.StudentCode,
                    FullName = source.FullName,
                    Email = source.Email,
                    PhoneNumber = source.PhoneNumber,
                    DateOfBirth = source.DateOfBirth,
                    UserId = source.UserId,
                    IsArchived = source.UserId == null ? source.IsArchived : !active,
                    FlaggedAtUtc = source.FlaggedAtUtc,
                    CreatedAtUtc = now
                };
                db.Students.Add(profile);
            }
            else
            {
                profile.UserId ??= source.UserId;
                if (active) profile.IsArchived = false;
                profile.FlaggedAtUtc ??= source.FlaggedAtUtc;
                profile.UpdatedAtUtc = now;
            }

            // Saved one by one: the next code looks at those already used.
            await db.SaveChangesAsync();
            codes.Add(profile.StudentCode);
            taken.Add(profile.Id);
            map[source.Id] = profile.Id;
        }

        return map;
    }

    // A confirmed parent known to the old teacher is known to the new one too.
    private static async Task CopyParentsAsync(
        ApplicationDbContext db, int from, int to, List<Student> students, DateTime now)
    {
        var studentUsers = students.Where(s => s.UserId != null).Select(s => s.UserId!).ToList();
        var parentIds = await db.Users
            .Where(u => studentUsers.Contains(u.Id) && u.ParentUserId != null &&
                        u.ParentLinkStatus == ParentLinks.Confirmed)
            .Select(u => u.ParentUserId!)
            .Distinct()
            .ToListAsync();
        var known = await db.WorkspaceMembers
            .Where(m => m.WorkspaceId == from && m.IsActive && parentIds.Contains(m.UserId))
            .Select(m => m.UserId)
            .ToListAsync();
        var already = await db.WorkspaceMembers
            .Where(m => m.WorkspaceId == to && known.Contains(m.UserId))
            .Select(m => m.UserId)
            .ToListAsync();

        db.WorkspaceMembers.AddRange(known.Except(already)
            .Select(id => new WorkspaceMember { WorkspaceId = to, UserId = id, JoinedAtUtc = now }));
    }

    // An old profile is archived only when nothing of the student's stays with
    // the old teacher.
    private static async Task ArchiveLeftBehindAsync(
        ApplicationDbContext db, int from, List<Student> profiles, DateTime now)
    {
        var ids = profiles.Select(s => s.Id).ToList();
        var withWork = await db.AttendanceRecords.Where(r => ids.Contains(r.StudentId)).Select(r => r.StudentId)
            .Union(db.HomeworkSubmissions.Where(s => ids.Contains(s.StudentId)).Select(s => s.StudentId))
            .Union(db.QuizAttempts.Where(a => ids.Contains(a.StudentId)).Select(a => a.StudentId))
            .Union(db.EbookAttempts.Where(a => ids.Contains(a.StudentId)).Select(a => a.StudentId))
            .Union(db.MonthlyPublications.Where(p => ids.Contains(p.StudentId)).Select(p => p.StudentId))
            .ToListAsync();
        var stillTaught = await db.GroupMembers
            .Where(m => m.Role == GroupRole.Student && m.Status == GroupMemberStatus.Active &&
                        m.Group.WorkspaceId == from)
            .Select(m => m.UserId)
            .Distinct()
            .ToListAsync();

        foreach (var profile in profiles.Where(p => !p.IsArchived && !withWork.Contains(p.Id) &&
                                                    (p.UserId == null || !stillTaught.Contains(p.UserId))))
        {
            profile.IsArchived = true;
            profile.UpdatedAtUtc = now;
        }

        await db.SaveChangesAsync();
    }

    // Files follow their rows. One that a staying row still shows (a copied
    // group shares its files) is copied instead.
    private static async Task MoveFilesAsync(
        ApplicationDbContext db, string area, int from, int to,
        IEnumerable<string> names, IQueryable<string> staying)
    {
        var wanted = names.Where(name => !string.IsNullOrEmpty(name)).Distinct().ToList();
        if (wanted.Count == 0) return;

        var shared = (await staying.Where(name => wanted.Contains(name)).ToListAsync())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var name in wanted)
        {
            var oldKey = DbFileStore.Key(area, from, name);
            var newKey = DbFileStore.Key(area, to, name);

            // The same name already there is the same file, from an earlier
            // move: nothing to do.
            if (shared.Contains(name))
            {
                await db.Database.ExecuteSqlInterpolatedAsync($@"
                    INSERT INTO StoredFiles ([Key], [Length], [Content], [CreatedAtUtc])
                    SELECT {newKey}, [Length], [Content], SYSUTCDATETIME() FROM StoredFiles
                    WHERE [Key] = {oldKey} AND NOT EXISTS (SELECT 1 FROM StoredFiles WHERE [Key] = {newKey})");
            }
            else
            {
                await db.Database.ExecuteSqlInterpolatedAsync($@"
                    UPDATE StoredFiles SET [Key] = {newKey}
                    WHERE [Key] = {oldKey} AND NOT EXISTS (SELECT 1 FROM StoredFiles WHERE [Key] = {newKey})");
            }
        }
    }

    private static Task<string?> NameOfAsync(ApplicationDbContext db, string userId) =>
        db.Users
            .Where(u => u.Id == userId)
            .Select(u => string.IsNullOrEmpty(u.FullName) ? u.Email : u.FullName)
            .FirstOrDefaultAsync();

    // A notice that fails does not undo the move.
    private async Task NotifyAsync(string userId, string title, string message, string link)
    {
        try
        {
            await notifications.CreateAsync(null, userId, NotificationType.System, title, message, link);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The group move notice could not be sent");
        }
    }

    private static OrganizationOperationException Error(int status, string message) => new(status, message);
}

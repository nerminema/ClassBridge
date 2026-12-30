using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public class AttendanceService
{
    private const int PageSize = 30;
    private const int MaxSessions = 100;

    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;
    private readonly NotificationService _notifications;
    private readonly ILogger<AttendanceService> _logger;

    public AttendanceService(
        IDbContextFactory<ApplicationDbContext> contextFactory,
        NotificationService notifications,
        ILogger<AttendanceService> logger)
    {
        _contextFactory = contextFactory;
        _notifications = notifications;
        _logger = logger;
    }

    private sealed record Access(
        string UserId,
        string Role,
        int? WorkspaceId,
        List<int> GroupIds,
        Dictionary<int, AttendanceAccess>? Levels = null)
    {
        public AttendanceAccess Level(int? groupId) => IsTeacher ? AttendanceAccess.Correct :
            groupId is int id && Levels != null ? Levels.GetValueOrDefault(id, AttendanceAccess.Blocked) : AttendanceAccess.Blocked;

        public bool IsTeacher => Role == AppRoles.Teacher;

        public bool IsAssistant => Role == AppRoles.Assistant;

        public bool IsStaff => IsTeacher || IsAssistant;
    }

    private sealed class HistoryRow
    {
        public int RecordId { get; set; }
        public int SessionId { get; set; }
        public string SessionTitle { get; set; } = string.Empty;
        public DateTime SessionStartsAtUtc { get; set; }
        public int? GroupId { get; set; }
        public string? GroupName { get; set; }
        public int StudentId { get; set; }
        public string StudentName { get; set; } = string.Empty;
        public AttendanceStatus Status { get; set; }
        public string? Note { get; set; }
        public string MarkedByUserId { get; set; } = string.Empty;
        public DateTime UpdatedAtUtc { get; set; }
        public bool WasCorrected { get; set; }
        public AttendanceMethod Method { get; set; }
    }

    // ------------------------------------------------------------ SCR-36

    public async Task<List<AttendanceSessionItem>> GetSessionsAsync(
        ClaimsPrincipal user,
        DateTime? fromUtc,
        DateTime? toUtc,
        int? groupId,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var access = await GetAccessAsync(context, user);
        RequireStaff(access);

        var query = StaffSessions(context, access);

        if (fromUtc is not null)
        {
            query = query.Where(s => s.StartsAtUtc >= fromUtc);
        }

        if (toUtc is not null)
        {
            query = query.Where(s => s.StartsAtUtc < toUtc);
        }

        if (groupId is not null)
        {
            query = query.Where(s => s.GroupId == groupId);
        }

        var sessions = await query
            .AsNoTracking()
            .OrderByDescending(s => s.StartsAtUtc)
            .Take(MaxSessions)
            .Select(s => new
            {
                s.Id,
                s.Title,
                s.GroupId,
                GroupName = s.Group != null ? s.Group.Name : null,
                s.StartsAtUtc,
                s.EndsAtUtc,
                IsCancelled = s.Status == SessionStatus.Cancelled,
                IsLessonAttendance = s.AttendanceForLessonId != null
            })
            .ToListAsync(cancellationToken);

        var sessionIds = sessions.Select(s => s.Id).ToList();

        var marked = await context.AttendanceRecords
            .AsNoTracking()
            .Where(r => sessionIds.Contains(r.SessionId))
            .GroupBy(r => r.SessionId)
            .Select(g => new { SessionId = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var studentCounts = new Dictionary<int, int>();

        foreach (var key in sessions.Select(s => s.GroupId ?? 0).Distinct())
        {
            studentCounts[key] = await GroupAccess
                .ExpectedStudents(
                    context,
                    access.WorkspaceId!.Value,
                    key == 0 ? null : key)
                .CountAsync(cancellationToken);
        }

        return sessions.Select(s => new AttendanceSessionItem
        {
            SessionId = s.Id,
            Title = s.Title,
            GroupId = s.GroupId,
            GroupName = s.GroupName,
            StartsAtUtc = s.StartsAtUtc,
            EndsAtUtc = s.EndsAtUtc,
            IsCancelled = s.IsCancelled,
            IsLessonAttendance = s.IsLessonAttendance,
            StudentCount = studentCounts.GetValueOrDefault(s.GroupId ?? 0),
            MarkedCount = marked
                .FirstOrDefault(m => m.SessionId == s.Id)?.Count ?? 0
        }).ToList();
    }

    public async Task<AttendanceRegister?> GetRegisterAsync(
        ClaimsPrincipal user,
        int sessionId,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var access = await GetAccessAsync(context, user);
        RequireStaff(access);

        var session = await LoadSessionAsync(
            context, access, sessionId, cancellationToken);

        return session is null
            ? null
            : await BuildRegisterAsync(context, session, access, cancellationToken);
    }

    public async Task<AttendanceRegister?> SaveRegisterAsync(
        ClaimsPrincipal user,
        int sessionId,
        SaveAttendanceRequest request,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var access = await GetAccessAsync(context, user);
        RequireStaff(access);

        var session = await LoadSessionAsync(
            context, access, sessionId, cancellationToken);

        if (session is null)
        {
            return null;
        }

        if (session.Status == SessionStatus.Cancelled)
        {
            throw new ValidationException(
                "Attendance cannot be taken for a cancelled session.");
        }

        var level = access.Level(session.GroupId);
        if (level < AttendanceAccess.Mark) throw new UnauthorizedAccessException();

        if (request.Entries.Count == 0)
        {
            throw new ValidationException("Mark at least one student.");
        }

        if (request.Entries.GroupBy(e => e.StudentId).Any(g => g.Count() > 1))
        {
            throw new ValidationException(
                "A student appears more than once.");
        }

        var expectedIds = await GroupAccess
            .ExpectedStudents(context, session.WorkspaceId, session.GroupId)
            .Select(s => s.Id)
            .ToListAsync(cancellationToken);

        var entries = new List<(int StudentId, AttendanceStatus Status, string? Note)>();

        foreach (var entry in request.Entries)
        {
            if (!expectedIds.Contains(entry.StudentId))
            {
                throw new ValidationException(
                    "A selected student does not belong to this session's group.");
            }

            if (!Enum.IsDefined(entry.Status))
            {
                throw new ValidationException("The attendance status is not valid.");
            }

            entries.Add((entry.StudentId, entry.Status, NormalizeNote(entry.Note)));
        }

        var existing = await context.AttendanceRecords
            .Where(r => r.SessionId == session.Id)
            .ToDictionaryAsync(r => r.StudentId, cancellationToken);

        if (level == AttendanceAccess.Mark && entries.Any(e => existing.ContainsKey(e.StudentId)))
            throw new UnauthorizedAccessException();

        var reason = request.Reason?.Trim();

        var changesExisting = entries.Any(e =>
            existing.TryGetValue(e.StudentId, out var record) &&
            record.Status != e.Status);

        if (changesExisting && string.IsNullOrWhiteSpace(reason))
        {
            throw new ValidationException(
                "Add a reason to change students who were already marked.");
        }

        if (reason is not null && reason.Length > AttendanceLimits.MaxReasonLength)
        {
            throw new ValidationException(
                $"The reason must be {AttendanceLimits.MaxReasonLength} characters or fewer.");
        }

        var affected = entries
            .Where(e => !existing.TryGetValue(e.StudentId, out var record) ||
                        record.Status != e.Status)
            .Select(e => e.StudentId)
            .ToList();

        var before = await ComputeStatsAsync(
            context, session.WorkspaceId, session.GroupId, affected, cancellationToken);

        var now = DateTime.UtcNow;
        var notify = new List<(int StudentId, AttendanceStatus Status)>();

        foreach (var entry in entries)
        {
            if (existing.TryGetValue(entry.StudentId, out var record))
            {
                if (record.Status != entry.Status)
                {
                    context.AttendanceChanges.Add(new AttendanceChange
                    {
                        RecordId = record.Id,
                        OldStatus = record.Status,
                        NewStatus = entry.Status,
                        Reason = reason!,
                        ChangedByUserId = access.UserId,
                        ChangedAtUtc = now
                    });

                    record.Status = entry.Status;
                    record.Method = AttendanceMethod.Staff;
                    record.MarkedByUserId = access.UserId;
                    record.UpdatedAtUtc = now;
                    notify.Add((entry.StudentId, entry.Status));
                }

                if (record.Note != entry.Note)
                {
                    record.Note = entry.Note;
                    record.UpdatedAtUtc = now;
                }
            }
            else
            {
                context.AttendanceRecords.Add(new AttendanceRecord
                {
                    WorkspaceId = session.WorkspaceId,
                    SessionId = session.Id,
                    StudentId = entry.StudentId,
                    Status = entry.Status,
                    Note = entry.Note,
                    MarkedByUserId = access.UserId,
                    MarkedAtUtc = now
                });

                notify.Add((entry.StudentId, entry.Status));
            }
        }

        await context.SaveChangesAsync(cancellationToken);

        await AfterChangeAsync(context, session, notify, affected, before, cancellationToken);

        return await BuildRegisterAsync(context, session, access, cancellationToken);
    }

    // ------------------------------------------------------------ SCR-37

    public async Task<AttendanceHistoryResponse> GetHistoryAsync(
        ClaimsPrincipal user,
        int? groupId,
        int? studentId,
        DateTime? fromUtc,
        DateTime? toUtc,
        int page,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var access = await GetAccessAsync(context, user);
        RequireStaff(access);

        page = Math.Max(1, page);

        var query = HistoryQuery(context, access);

        if (groupId is not null)
        {
            query = query.Where(h => h.GroupId == groupId);
        }

        if (studentId is not null)
        {
            query = query.Where(h => h.StudentId == studentId);
        }

        if (fromUtc is not null)
        {
            query = query.Where(h => h.SessionStartsAtUtc >= fromUtc);
        }

        if (toUtc is not null)
        {
            query = query.Where(h => h.SessionStartsAtUtc < toUtc);
        }

        var total = await query.CountAsync(cancellationToken);

        var rows = await query
            .OrderByDescending(h => h.SessionStartsAtUtc)
            .ThenBy(h => h.StudentName)
            .Skip((page - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync(cancellationToken);

        return new AttendanceHistoryResponse
        {
            Items = await ToItemsAsync(context, access, rows, cancellationToken),
            TotalCount = total,
            Page = page,
            PageSize = PageSize
        };
    }

    public async Task<AttendanceHistoryItem?> CorrectAsync(
        ClaimsPrincipal user,
        int recordId,
        CorrectAttendanceRequest request,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var access = await GetAccessAsync(context, user);
        RequireStaff(access);

        var record = await context.AttendanceRecords.FirstOrDefaultAsync(
            r => r.Id == recordId && r.WorkspaceId == access.WorkspaceId,
            cancellationToken);

        if (record is null)
        {
            return null;
        }

        var session = await LoadSessionAsync(
            context, access, record.SessionId, cancellationToken);

        if (session is null)
        {
            return null;
        }

        if (access.Level(session.GroupId) != AttendanceAccess.Correct) throw new UnauthorizedAccessException();

        if (!Enum.IsDefined(request.Status))
        {
            throw new ValidationException("The attendance status is not valid.");
        }

        var reason = request.Reason?.Trim() ?? string.Empty;

        if (reason.Length == 0)
        {
            throw new ValidationException("A reason is required for a correction.");
        }

        if (reason.Length > AttendanceLimits.MaxReasonLength)
        {
            throw new ValidationException(
                $"The reason must be {AttendanceLimits.MaxReasonLength} characters or fewer.");
        }

        var note = NormalizeNote(request.Note);

        if (record.Status == request.Status && record.Note == note)
        {
            throw new ValidationException("Nothing was changed.");
        }

        var statusChanged = record.Status != request.Status;
        var before = statusChanged
            ? await ComputeStatsAsync(
                context, record.WorkspaceId, session.GroupId,
                [record.StudentId], cancellationToken)
            : [];

        var now = DateTime.UtcNow;

        if (statusChanged)
        {
            context.AttendanceChanges.Add(new AttendanceChange
            {
                RecordId = record.Id,
                OldStatus = record.Status,
                NewStatus = request.Status,
                Reason = reason,
                ChangedByUserId = access.UserId,
                ChangedAtUtc = now
            });

            record.Status = request.Status;
            record.Method = AttendanceMethod.Staff;
            record.MarkedByUserId = access.UserId;
        }

        record.Note = note;
        record.UpdatedAtUtc = now;

        await context.SaveChangesAsync(cancellationToken);

        if (statusChanged)
        {
            await AfterChangeAsync(
                context,
                session,
                [(record.StudentId, record.Status)],
                [record.StudentId],
                before,
                cancellationToken);
        }

        var row = await HistoryQuery(context, access)
            .FirstOrDefaultAsync(h => h.RecordId == recordId, cancellationToken);

        return row is null
            ? null
            : (await ToItemsAsync(context, access, [row], cancellationToken))[0];
    }

    public async Task<List<AttendanceChangeItem>?> GetChangesAsync(
        ClaimsPrincipal user,
        int recordId,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var access = await GetAccessAsync(context, user);
        RequireStaff(access);

        var visible = await HistoryQuery(context, access)
            .AnyAsync(h => h.RecordId == recordId, cancellationToken);

        if (!visible)
        {
            return null;
        }

        var changes = await context.AttendanceChanges
            .AsNoTracking()
            .Where(c => c.RecordId == recordId)
            .OrderByDescending(c => c.ChangedAtUtc)
            .ToListAsync(cancellationToken);

        var names = await GetNamesAsync(
            context,
            changes.Select(c => c.ChangedByUserId).Distinct().ToList(),
            cancellationToken);

        return changes.Select(c => new AttendanceChangeItem
        {
            ChangedAtUtc = c.ChangedAtUtc,
            ChangedByName = names.GetValueOrDefault(c.ChangedByUserId, "Unknown user"),
            OldStatus = c.OldStatus,
            NewStatus = c.NewStatus,
            Reason = c.Reason
        }).ToList();
    }

    // ------------------------------------------------------------ SCR-38

    // Groups the viewer can pick in the filters (staff only).
    public async Task<AttendanceClock> GetClockAsync(ClaimsPrincipal user)
    {
        await using var db = await _contextFactory.CreateDbContextAsync();
        var access = await GetAccessAsync(db, user);
        if (!access.IsStaff)
        {
            var profiles = db.Students.Where(s => !s.IsArchived);
            if (access.Role == AppRoles.Parent)
            {
                var children = db.Users.Where(u => u.ParentUserId == access.UserId &&
                    !u.IsDisabled && u.ParentLinkStatus == ParentLinks.Confirmed).Select(u => u.Id);
                profiles = profiles.Where(s => s.UserId != null && children.Contains(s.UserId));
            }
            else profiles = profiles.Where(s => s.UserId == access.UserId);
            var zones = await profiles.Select(s => s.Workspace.TimeZoneId).Distinct().Take(2).ToListAsync();
            // A combined date filter needs one explicit reference zone.
            return zones.Count == 1 ? new AttendanceClock(zones[0]) : new AttendanceClock("UTC");
        }
        return await db.Workspaces.Where(w => w.Id == access.WorkspaceId)
            .Select(w => new AttendanceClock(w.TimeZoneId, w.AttendanceThreshold)).SingleAsync();
    }

    public async Task<List<GroupOption>> GetGroupsAsync(
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var access = await GetAccessAsync(context, user);

        if (!access.IsStaff)
        {
            return [];
        }

        var groups = context.Groups
            .AsNoTracking()
            .Where(g => g.WorkspaceId == access.WorkspaceId && !g.IsArchived);

        if (access.IsAssistant)
        {
            groups = groups.Where(g => access.GroupIds.Contains(g.Id));
        }

        return await groups
            .OrderBy(g => g.Name)
            .Select(g => new GroupOption { Id = g.Id, Name = g.Name })
            .ToListAsync(cancellationToken);
    }

    public async Task<AttendanceSummaryResponse> GetSummaryAsync(
        ClaimsPrincipal user,
        int? groupId,
        DateTime? fromUtc,
        DateTime? toUtc,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var access = await GetAccessAsync(context, user);

        List<(int Id, string Name, string? Code)> students;

        if (access.IsStaff)
        {
            if (access.IsAssistant)
            {
                if (groupId is null || !access.GroupIds.Contains(groupId.Value))
                {
                    throw new ValidationException("Choose one of your groups.");
                }
            }

            var list = await GroupAccess
                .ExpectedStudents(context, access.WorkspaceId!.Value, groupId)
                .AsNoTracking()
                .OrderBy(s => s.FullName)
                .Select(s => new { s.Id, s.FullName, s.StudentCode })
                .ToListAsync(cancellationToken);

            students = list.Select(s => (s.Id, s.FullName, (string?)s.StudentCode)).ToList();
        }
        else
        {
            var userIds = new List<string> { access.UserId };

            if (access.Role == AppRoles.Parent)
            {
                userIds = await context.Users
                    .AsNoTracking()
                    .Where(u => u.ParentUserId == access.UserId &&
                                u.ParentLinkStatus == ParentLinks.Confirmed)
                    .Select(u => u.Id)
                    .ToListAsync(cancellationToken);
            }

            var list = await context.Students
                .AsNoTracking()
                .Where(s => s.UserId != null &&
                            userIds.Contains(s.UserId) &&
                            !s.IsArchived)
                .OrderBy(s => s.FullName)
                .Select(s => new { s.Id, s.FullName, s.StudentCode })
                .ToListAsync(cancellationToken);

            students = list.Select(s => (s.Id, s.FullName, (string?)s.StudentCode)).ToList();
        }

        var studentIds = students.Select(s => s.Id).ToList();

        var query =
            from r in context.AttendanceRecords.AsNoTracking()
            join s in context.ClassSessions.AsNoTracking()
                on r.SessionId equals s.Id
            where studentIds.Contains(r.StudentId) &&
                  s.Status != SessionStatus.Cancelled
            select new { r.StudentId, r.Status, r.SessionId, s.GroupId, s.StartsAtUtc };

        if (groupId is not null)
        {
            query = query.Where(x => x.GroupId == groupId);
        }

        if (fromUtc is not null)
        {
            query = query.Where(x => x.StartsAtUtc >= fromUtc);
        }

        if (toUtc is not null)
        {
            query = query.Where(x => x.StartsAtUtc < toUtc);
        }

        var records = await query.ToListAsync(cancellationToken);

        var rules = await context.Students.Where(s => studentIds.Contains(s.Id))
            .Select(s => new { s.Id, s.Workspace.Name, s.Workspace.TimeZoneId, s.Workspace.AttendanceThreshold })
            .ToDictionaryAsync(s => s.Id, cancellationToken);

        var rows = students.Where(s => rules.ContainsKey(s.Id)).Select(student =>
        {
            var mine = records.Where(r => r.StudentId == student.Id).ToList();
            var present = mine.Count(r => r.Status == AttendanceStatus.Present);
            var absent = mine.Count(r => r.Status == AttendanceStatus.Absent);
            var late = mine.Count(r => r.Status == AttendanceStatus.Late);
            var excused = mine.Count(r => r.Status == AttendanceStatus.Excused);
            var counted = present + late + absent;

            return new AttendanceSummaryRow
            {
                Threshold = rules[student.Id].AttendanceThreshold,
                WorkspaceName = rules[student.Id].Name,
                ZoneId = rules[student.Id].TimeZoneId,
                StudentId = student.Id,
                StudentName = student.Name,
                StudentCode = student.Code,
                Present = present,
                Absent = absent,
                Late = late,
                Excused = excused,
                Percent = counted == 0
                    ? null
                    : Math.Round((present + late) * 100m / counted, 1)
            };
        }).ToList();

        return new AttendanceSummaryResponse
        {
            Rows = rows,
            SessionCount = records.Select(r => r.SessionId).Distinct().Count()
        };
    }

    // ------------------------------------------------------- lesson codes

    // A student's own attendance, from a lesson's code. What staff already
    // recorded stays, except an absence: the student did turn up after all.
    // Added is false when nothing changed. The caller has checked that the
    // student belongs to the session's group.
    internal async Task<(bool Added, AttendanceStatus Status)> RecordScanAsync(
        ApplicationDbContext context,
        ClassSession session,
        int studentId,
        string studentUserId,
        AttendanceMethod method,
        CancellationToken cancellationToken = default)
    {
        var record = await context.AttendanceRecords.FirstOrDefaultAsync(
            r => r.SessionId == session.Id && r.StudentId == studentId, cancellationToken);

        if (record is not null && record.Status != AttendanceStatus.Absent)
        {
            return (false, record.Status);
        }

        var before = await ComputeStatsAsync(
            context, session.WorkspaceId, session.GroupId, [studentId], cancellationToken);
        var now = DateTime.UtcNow;

        if (record is null)
        {
            context.AttendanceRecords.Add(new AttendanceRecord
            {
                WorkspaceId = session.WorkspaceId,
                SessionId = session.Id,
                StudentId = studentId,
                Status = AttendanceStatus.Present,
                Method = method,
                MarkedByUserId = studentUserId,
                MarkedAtUtc = now
            });
        }
        else
        {
            context.AttendanceChanges.Add(new AttendanceChange
            {
                RecordId = record.Id,
                OldStatus = record.Status,
                NewStatus = AttendanceStatus.Present,
                Reason = method == AttendanceMethod.VideoQr
                    ? "Watched the lesson video"
                    : "Scanned the lesson code",
                ChangedByUserId = studentUserId,
                ChangedAtUtc = now
            });
            record.Status = AttendanceStatus.Present;
            record.Method = method;
            record.MarkedByUserId = studentUserId;
            record.UpdatedAtUtc = now;
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // The same student, twice at once: the first one counts.
            context.ChangeTracker.Clear();
            var saved = await context.AttendanceRecords.AsNoTracking()
                .Where(r => r.SessionId == session.Id && r.StudentId == studentId)
                .Select(r => (AttendanceStatus?)r.Status)
                .FirstOrDefaultAsync(cancellationToken);
            if (saved is null) throw;
            return (false, saved.Value);
        }

        await AfterChangeAsync(
            context, session, [(studentId, AttendanceStatus.Present)], [studentId], before, cancellationToken);

        return (true, AttendanceStatus.Present);
    }

    // ------------------------------------------------------------ helpers

    private async Task AfterChangeAsync(
        ApplicationDbContext context,
        ClassSession session,
        List<(int StudentId, AttendanceStatus Status)> notify,
        List<int> affected,
        Dictionary<int, (int Counted, int Attended)> before,
        CancellationToken cancellationToken)
    {
        try
        {
            var studentIds = notify.Select(n => n.StudentId)
                .Concat(affected)
                .Distinct()
                .ToList();

            var students = await context.Students
                .AsNoTracking()
                .Where(s => studentIds.Contains(s.Id))
                .Select(s => new { s.Id, s.FullName, s.UserId })
                .ToListAsync(cancellationToken);

            var userIds = students
                .Where(s => s.UserId is not null)
                .Select(s => s.UserId!)
                .ToList();

            var parents = await GetParentMapAsync(context, userIds, cancellationToken);
            var date = LocalDate(session.StartsAtUtc);

            foreach (var (studentId, status) in notify)
            {
                if (status == AttendanceStatus.Present)
                {
                    continue;
                }

                var student = students.First(s => s.Id == studentId);

                var (title, what) = status switch
                {
                    AttendanceStatus.Absent => ("Absence recorded", "absent"),
                    AttendanceStatus.Late => ("Late arrival recorded", "late"),
                    _ => ("Excused absence recorded", "excused")
                };

                var message =
                    $"{student.FullName} was marked {what} in \"{session.Title}\" on {date}.";

                var recipients = new List<string>();

                if (student.UserId is not null &&
                    parents.TryGetValue(student.UserId, out var parentId))
                {
                    recipients.Add(parentId);
                }

                // The student hears about an absence or a late arrival too.
                if (status is AttendanceStatus.Absent or AttendanceStatus.Late &&
                    student.UserId is not null)
                {
                    recipients.Add(student.UserId);
                }

                foreach (var recipient in recipients.Distinct())
                {
                    await NotifyAsync(
                        session.WorkspaceId, recipient, title, message);
                }
            }

            var after = await ComputeStatsAsync(
                context, session.WorkspaceId, session.GroupId, affected, cancellationToken);

            var policy = await context.Workspaces
                .Where(w => w.Id == session.WorkspaceId)
                .Select(w => new { w.OwnerUserId, w.AttendanceThreshold })
                .SingleAsync(cancellationToken);
            var teacherId = policy.OwnerUserId;

            foreach (var studentId in affected)
            {
                var wasLow = IsLow(before.GetValueOrDefault(studentId), policy.AttendanceThreshold);
                var nowStats = after.GetValueOrDefault(studentId);

                if (wasLow || !IsLow(nowStats, policy.AttendanceThreshold))
                {
                    continue;
                }

                var student = students.First(s => s.Id == studentId);
                var percent = nowStats.Attended * 100m / nowStats.Counted;

                var message =
                    $"{student.FullName}'s attendance is {percent:0.#}%, below {policy.AttendanceThreshold:0}%.";

                var recipients = new List<string>();

                if (!string.IsNullOrWhiteSpace(teacherId))
                {
                    recipients.Add(teacherId);
                }

                // The group's assistants follow attendance too.
                if (session.GroupId is { } sessionGroup)
                {
                    recipients.AddRange(await context.GroupMembers
                        .AsNoTracking()
                        .Where(member =>
                            member.GroupId == sessionGroup &&
                            member.Role == GroupRole.Assistant &&
                            member.Status == GroupMemberStatus.Active)
                        .Select(member => member.UserId)
                        .ToListAsync(cancellationToken));
                }

                if (student.UserId is not null &&
                    parents.TryGetValue(student.UserId, out var parentId))
                {
                    recipients.Add(parentId);
                }

                foreach (var recipient in recipients.Distinct())
                {
                    await NotifyAsync(
                        session.WorkspaceId, recipient, "Low attendance", message);
                }
            }

            // The fourth absence in a group: the student and the parent hear
            // that it is now more than three.
            var absentNow = notify
                .Where(n => n.Status == AttendanceStatus.Absent)
                .Select(n => n.StudentId)
                .Distinct()
                .ToList();

            if (absentNow.Count > 0)
            {
                var absences = await (
                    from r in context.AttendanceRecords.AsNoTracking()
                    join s in context.ClassSessions.AsNoTracking()
                        on r.SessionId equals s.Id
                    where r.WorkspaceId == session.WorkspaceId &&
                          s.GroupId == session.GroupId &&
                          s.Status != SessionStatus.Cancelled &&
                          r.Status == AttendanceStatus.Absent &&
                          absentNow.Contains(r.StudentId)
                    group r by r.StudentId into g
                    select new { StudentId = g.Key, Count = g.Count() })
                    .ToListAsync(cancellationToken);

                foreach (var row in absences.Where(a => a.Count == AttendanceLimits.AbsenceWarningAfter + 1))
                {
                    var student = students.First(s => s.Id == row.StudentId);

                    if (student.UserId is null)
                    {
                        continue;
                    }

                    var warning =
                        $"{student.FullName} has now been absent {row.Count} times, " +
                        $"more than {AttendanceLimits.AbsenceWarningAfter}.";

                    var warned = new List<string> { student.UserId };

                    if (parents.TryGetValue(student.UserId, out var parent))
                    {
                        warned.Add(parent);
                    }

                    foreach (var recipient in warned)
                    {
                        await NotifyAsync(
                            session.WorkspaceId, recipient, "Absent more than 3 times", warning);
                    }
                }
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Could not send attendance notifications for session {SessionId}.",
                session.Id);
        }
    }

    private async Task NotifyAsync(
        int workspaceId,
        string recipientUserId,
        string title,
        string message)
    {
        try
        {
            await _notifications.CreateAsync(
                workspaceId,
                recipientUserId,
                NotificationType.Attendance,
                title,
                message,
                "/attendance/summary");
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Could not create an attendance notification.");
        }
    }

    private static bool IsLow((int Counted, int Attended) stats, int threshold) =>
        stats.Counted >= AttendanceLimits.MinSessionsForAlert &&
        stats.Attended * 100m / stats.Counted < threshold;

    // Counted = Present + Late + Absent, Attended = Present + Late.
    private static async Task<Dictionary<int, (int Counted, int Attended)>>
        ComputeStatsAsync(
            ApplicationDbContext context,
            int workspaceId,
            int? groupId,
            List<int> studentIds,
            CancellationToken cancellationToken)
    {
        var rows = await (
            from r in context.AttendanceRecords.AsNoTracking()
            join s in context.ClassSessions.AsNoTracking()
                on r.SessionId equals s.Id
            where r.WorkspaceId == workspaceId &&
                  s.GroupId == groupId &&
                  s.Status != SessionStatus.Cancelled &&
                  studentIds.Contains(r.StudentId)
            group r by new { r.StudentId, r.Status } into g
            select new { g.Key.StudentId, g.Key.Status, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var result = new Dictionary<int, (int Counted, int Attended)>();

        foreach (var row in rows)
        {
            result.TryGetValue(row.StudentId, out var current);

            var attended = row.Status is AttendanceStatus.Present or AttendanceStatus.Late
                ? row.Count
                : 0;
            var counted = row.Status == AttendanceStatus.Excused ? 0 : row.Count;

            result[row.StudentId] =
                (current.Counted + counted, current.Attended + attended);
        }

        return result;
    }

    private static async Task<Dictionary<string, string>> GetParentMapAsync(
        ApplicationDbContext context,
        List<string> studentUserIds,
        CancellationToken cancellationToken)
    {
        var rows = await context.Users
            .AsNoTracking()
            .Where(u => studentUserIds.Contains(u.Id) &&
                        u.ParentUserId != null &&
                        u.ParentLinkStatus == ParentLinks.Confirmed)
            .Select(u => new { u.Id, ParentId = u.ParentUserId! })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(r => r.Id, r => r.ParentId);
    }

    private static IQueryable<HistoryRow> HistoryQuery(
        ApplicationDbContext context,
        Access access)
    {
        return
            from r in context.AttendanceRecords
            join s in StaffSessions(context, access) on r.SessionId equals s.Id
            join st in context.Students on r.StudentId equals st.Id
            select new HistoryRow
            {
                RecordId = r.Id,
                SessionId = s.Id,
                SessionTitle = s.Title,
                SessionStartsAtUtc = s.StartsAtUtc,
                GroupId = s.GroupId,
                GroupName = s.Group != null ? s.Group.Name : null,
                StudentId = st.Id,
                StudentName = st.FullName,
                Status = r.Status,
                Note = r.Note,
                Method = r.Method,
                MarkedByUserId = r.MarkedByUserId,
                UpdatedAtUtc = r.UpdatedAtUtc ?? r.MarkedAtUtc,
                WasCorrected = context.AttendanceChanges.Any(c => c.RecordId == r.Id)
            };
    }

    private static async Task<List<AttendanceHistoryItem>> ToItemsAsync(
        ApplicationDbContext context,
        Access access,
        List<HistoryRow> rows,
        CancellationToken cancellationToken)
    {
        var names = await GetNamesAsync(
            context,
            rows.Select(r => r.MarkedByUserId).Distinct().ToList(),
            cancellationToken);

        return rows.Select(r => new AttendanceHistoryItem
        {
            CanCorrect = access.Level(r.GroupId) == AttendanceAccess.Correct,
            RecordId = r.RecordId,
            SessionId = r.SessionId,
            SessionTitle = r.SessionTitle,
            SessionStartsAtUtc = r.SessionStartsAtUtc,
            GroupName = r.GroupName,
            StudentId = r.StudentId,
            StudentName = r.StudentName,
            Status = r.Status,
            Note = r.Note,
            Method = r.Method,
            MarkedByName = names.GetValueOrDefault(r.MarkedByUserId, "Unknown user"),
            UpdatedAtUtc = r.UpdatedAtUtc,
            WasCorrected = r.WasCorrected
        }).ToList();
    }

    private static async Task<AttendanceRegister> BuildRegisterAsync(
        ApplicationDbContext context,
        ClassSession session,
        Access access,
        CancellationToken cancellationToken)
    {
        var students = await GroupAccess
            .ExpectedStudents(context, session.WorkspaceId, session.GroupId)
            .AsNoTracking()
            .OrderBy(s => s.FullName)
            .Select(s => new { s.Id, s.FullName, s.StudentCode })
            .ToListAsync(cancellationToken);

        var records = await context.AttendanceRecords
            .AsNoTracking()
            .Where(r => r.SessionId == session.Id)
            .ToListAsync(cancellationToken);

        var parentPhones = access.Level(session.GroupId) >= AttendanceAccess.Mark
            ? await ParentLinkRequestService.ParentPhonesAsync(context, records
                .Where(r => r.Status == AttendanceStatus.Absent)
                .Select(r => r.StudentId).ToList())
            : [];

        return new AttendanceRegister
        {
            Level = access.Level(session.GroupId),
            ZoneId = await context.Workspaces.Where(w => w.Id == session.WorkspaceId)
                .Select(w => w.TimeZoneId).SingleAsync(cancellationToken),
            SessionId = session.Id,
            Title = session.Title,
            GroupName = session.Group?.Name,
            StartsAtUtc = session.StartsAtUtc,
            EndsAtUtc = session.EndsAtUtc,
            IsCancelled = session.Status == SessionStatus.Cancelled,
            IsSaved = records.Count > 0,
            Students = students.Select(s =>
            {
                var record = records.FirstOrDefault(r => r.StudentId == s.Id);

                return new AttendanceStudentRow
                {
                    StudentId = s.Id,
                    StudentName = s.FullName,
                    StudentCode = s.StudentCode,
                    Status = record?.Status,
                    Method = record?.Method ?? AttendanceMethod.Staff,
                    Note = record?.Note,
                    ParentPhone = parentPhones.GetValueOrDefault(s.Id)
                };
            }).ToList()
        };
    }

    private static Task<ClassSession?> LoadSessionAsync(
        ApplicationDbContext context,
        Access access,
        int sessionId,
        CancellationToken cancellationToken)
    {
        return StaffSessions(context, access)
            .Include(s => s.Group)
            .FirstOrDefaultAsync(s => s.Id == sessionId, cancellationToken);
    }

    // Teachers see every session of the workspace. Assistants see only the
    // sessions of the groups they assist.
    private static IQueryable<ClassSession> StaffSessions(
        ApplicationDbContext context,
        Access access)
    {
        var sessions = context.ClassSessions
            .Where(s => s.WorkspaceId == access.WorkspaceId);

        return access.IsTeacher
            ? sessions
            : sessions.Where(s =>
                s.GroupId != null && access.GroupIds.Contains(s.GroupId.Value));
    }

    private static string? NormalizeNote(string? note)
    {
        var text = note?.Trim();

        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        if (text.Length > AttendanceLimits.MaxNoteLength)
        {
            throw new ValidationException(
                $"A note must be {AttendanceLimits.MaxNoteLength} characters or fewer.");
        }

        return text;
    }

    private static string LocalDate(DateTime utc)
    {
        foreach (var id in new[] { "Egypt Standard Time", "Africa/Cairo" })
        {
            try
            {
                var zone = TimeZoneInfo.FindSystemTimeZoneById(id);

                return TimeZoneInfo
                    .ConvertTimeFromUtc(
                        DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone)
                    .ToString("dd MMM yyyy");
            }
            catch (TimeZoneNotFoundException)
            {
            }
        }

        return utc.ToString("dd MMM yyyy");
    }

    private static async Task<Dictionary<string, string>> GetNamesAsync(
        ApplicationDbContext context,
        List<string> userIds,
        CancellationToken cancellationToken)
    {
        var users = await context.Users
            .AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName, u.UserName })
            .ToListAsync(cancellationToken);

        return users.ToDictionary(
            u => u.Id,
            u => string.IsNullOrWhiteSpace(u.FullName)
                ? u.UserName ?? "Unknown user"
                : u.FullName);
    }

    private static void RequireStaff(Access access)
    {
        if (!access.IsStaff)
        {
            throw new UnauthorizedAccessException();
        }
    }

    // Teachers and group assistants manage attendance. Students and parents
    // can only read their own summary.
    private static async Task<Access> GetAccessAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (user.Identity?.IsAuthenticated != true ||
            string.IsNullOrWhiteSpace(userId))
        {
            throw new UnauthorizedAccessException();
        }

        if (user.IsInRole(AppRoles.Teacher))
        {
            var workspaceId = await context.Workspaces
                .Where(workspace =>
                    workspace.IsActive &&
                    workspace.OwnerUserId == userId &&
                    workspace.Members.Any(member =>
                        member.UserId == userId &&
                        member.IsActive))
                .OrderBy(workspace => workspace.Id)
                .Select(workspace => (int?)workspace.Id)
                .FirstOrDefaultAsync();

            return new Access(
                userId,
                AppRoles.Teacher,
                workspaceId ?? throw new UnauthorizedAccessException(
                    "No accessible workspace was found."),
                []);
        }

        if (user.IsInRole(AppRoles.Assistant))
        {
            var groups = await context.GroupMembers
                .AsNoTracking()
                .Where(m => m.UserId == userId &&
                            m.Role == GroupRole.Assistant &&
                            m.Status == GroupMemberStatus.Active &&
                            !m.Group.IsArchived && m.Group.Workspace.IsActive &&
                            (m.AttendanceLevel == AttendanceAccess.View || m.AttendanceLevel == AttendanceAccess.Mark ||
                             m.AttendanceLevel == AttendanceAccess.Correct))
                .Select(m => new { m.GroupId, m.Group.WorkspaceId, m.AttendanceLevel })
                .ToListAsync();

            if (groups.Count == 0)
            {
                throw new UnauthorizedAccessException(
                    "You are not an assistant of any group.");
            }

            var workspaceId = groups.Min(g => g.WorkspaceId);

            return new Access(
                userId,
                AppRoles.Assistant,
                workspaceId,
                groups.Where(g => g.WorkspaceId == workspaceId)
                    .Select(g => g.GroupId).ToList(),
                groups.Where(g => g.WorkspaceId == workspaceId).ToDictionary(g => g.GroupId, g => g.AttendanceLevel));
        }

        if (user.IsInRole(AppRoles.Student))
        {
            return new Access(userId, AppRoles.Student, null, []);
        }

        if (user.IsInRole(AppRoles.Parent))
        {
            return new Access(userId, AppRoles.Parent, null, []);
        }

        throw new UnauthorizedAccessException();
    }
}
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// The teacher's workspace-wide screens: subjects (SCR-22), terms (SCR-23),
// staff (SCR-13), the audit log (SCR-76) and archived records (SCR-77).
// Only the teacher who owns the workspace uses them.
public sealed partial class WorkspaceService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    GroupService groups)
{
    public const int AuditPageSize = 50;
    public const int ArchivePageSize = 30;

    private static IQueryable<GroupMember> Assistants(ApplicationDbContext db, int workspaceId) =>
        db.GroupMembers.Where(m => m.Group.WorkspaceId == workspaceId && !m.Group.IsArchived &&
            m.Role == GroupRole.Assistant && m.Status == GroupMemberStatus.Active);

    public async Task<List<AssistantAccess>> GetPermissionsAsync(ClaimsPrincipal user)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var workspaceId = await GetWorkspaceIdAsync(db, user);
        return await Assistants(db, workspaceId).AsNoTracking()
            .OrderBy(m => m.User.FullName).ThenBy(m => m.Group.Name)
            .Select(m => new AssistantAccess(m.Id, m.User.FullName ?? "Assistant", m.User.Email ?? "",
                m.Group.Name, m.AttendanceLevel, m.ManageStudents)).ToListAsync();
    }

    public async Task SavePermissionsAsync(ClaimsPrincipal user, ChangeAssistantAccess change)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var workspaceId = await GetWorkspaceIdAsync(db, user);
        if (!Enum.IsDefined(change.Level)) throw Error(400, "Invalid attendance level.");
        var member = await Assistants(db, workspaceId).SingleOrDefaultAsync(m => m.Id == change.MemberId)
            ?? throw Error(404, "Active assistant assignment not found.");
        const string conflict = "Permissions changed. Reload before saving.";
        if (member.AttendanceLevel != change.Expected || member.ManageStudents != change.ExpectedManageStudents)
            throw Error(409, conflict);
        if (member.AttendanceLevel == change.Level && member.ManageStudents == change.ManageStudents) return;
        var details = $"Group {member.GroupId}. Attendance {member.AttendanceLevel} → {change.Level}. " +
            $"Manage students {member.ManageStudents} → {change.ManageStudents}.";
        member.AttendanceLevel = change.Level;
        member.ManageStudents = change.ManageStudents;
        WorkspaceAudit.Add(db, workspaceId, user, "staff.permissions", "GroupMember", Id(member.Id), member.UserId, details);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { throw Error(409, conflict); }
    }

    private static WorkspaceProfile Profile(Workspace w) => new()
    {
        TimeZoneId = w.TimeZoneId, AttendanceThreshold = w.AttendanceThreshold,
        Id = w.Id, Name = w.Name, ContactEmail = w.ContactEmail, ContactPhone = w.ContactPhone,
        Address = w.Address, LogoPng = w.LogoPng, Version = w.SettingsVersion
    };

    public async Task<WorkspaceProfile> GetProfileAsync(ClaimsPrincipal user)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var id = await GetWorkspaceIdAsync(db, user);
        return Profile(await db.Workspaces.AsNoTracking().SingleAsync(w => w.Id == id));
    }

    public async Task<WorkspaceProfile> SaveProfileAsync(ClaimsPrincipal user, WorkspaceProfile input)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var id = await GetWorkspaceIdAsync(db, user);
        const string conflict = "Workspace settings changed. Reload before saving again.";
        if (input.Id != id) throw Error(409, conflict);
        var w = await db.Workspaces.SingleAsync(x => x.Id == id);
        if (w.SettingsVersion != input.Version) throw Error(409, conflict);

        static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        input.Name = input.Name?.Trim() ?? "";
        input.ContactEmail = Clean(input.ContactEmail);
        input.ContactPhone = Clean(input.ContactPhone);
        input.Address = Clean(input.Address);
        Validate(input);
        if (input.LogoPng is { } logo && !HasPngHeader(logo))
            throw Error(400, "Choose a PNG logo up to 1024 × 1024 pixels and 256 KB.");

        if (!WorkspaceTime.Supported.Contains(input.TimeZoneId))
            throw Error(400, "Choose a supported time zone.");
        w.TimeZoneId = input.TimeZoneId;
        w.AttendanceThreshold = input.AttendanceThreshold;
        w.Name = input.Name;
        w.Address = input.Address;
        w.ContactPhone = input.ContactPhone;
        w.ContactEmail = input.ContactEmail;
        w.LogoPng = input.LogoPng;
        w.SettingsVersion = Guid.NewGuid();
        WorkspaceAudit.Add(db, id, user, "workspace.update", "Workspace", Id(id), w.Name);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { throw Error(409, conflict); }
        return Profile(w);
    }

    private static bool HasPngHeader(byte[] bytes) =>
        bytes.Length >= 45 &&
        bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) &&
        bytes.AsSpan(12, 4).SequenceEqual("IHDR"u8) &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16)) is > 0 and <= 1024 &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20)) is > 0 and <= 1024 &&
        bytes.AsSpan(bytes.Length - 8, 4).SequenceEqual("IEND"u8);

    // ============================================================ subjects

    public async Task<List<SubjectItem>> GetSubjectsAsync(ClaimsPrincipal user, bool includeArchived)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var workspaceId = await GetWorkspaceIdAsync(db, user);

        return await db.Subjects.AsNoTracking()
            .Where(s => s.WorkspaceId == workspaceId && (includeArchived || !s.IsArchived))
            .OrderBy(s => s.IsArchived).ThenBy(s => s.Name)
            .Select(s => new SubjectItem
            {
                Id = s.Id, Name = s.Name, Code = s.Code, IsArchived = s.IsArchived,
                GroupCount = db.Groups.Count(g => g.SubjectId == s.Id)
            })
            .ToListAsync();
    }

    public async Task<SubjectItem> SaveSubjectAsync(ClaimsPrincipal user, int? id, SaveSubjectRequest request)
    {
        request.Name = (request.Name ?? string.Empty).Trim();
        request.Code = string.IsNullOrWhiteSpace(request.Code) ? null : request.Code.Trim().ToUpperInvariant();
        Validate(request);

        await using var db = await contextFactory.CreateDbContextAsync();
        var workspaceId = await GetWorkspaceIdAsync(db, user);

        if (await db.Subjects.AnyAsync(s => s.WorkspaceId == workspaceId && s.Name == request.Name && s.Id != id))
            throw Error(400, $"A subject called \"{request.Name}\" already exists (it may be archived).");

        Subject subject;
        if (id is null)
        {
            subject = new Subject { WorkspaceId = workspaceId, Name = request.Name, Code = request.Code };
            db.Subjects.Add(subject);
            await SaveUniqueAsync(db, "subject");
            WorkspaceAudit.Add(db, workspaceId, user, "subject.create", "Subject", Id(subject.Id), subject.Name, subject.Code);
        }
        else
        {
            subject = await db.Subjects.FirstOrDefaultAsync(s => s.Id == id && s.WorkspaceId == workspaceId)
                      ?? throw Error(404, "The subject could not be found.");
            var details = Changes(("name", subject.Name, request.Name), ("code", subject.Code, request.Code));
            subject.Name = request.Name;
            subject.Code = request.Code;
            subject.UpdatedAtUtc = DateTime.UtcNow;
            if (details is not null)
                WorkspaceAudit.Add(db, workspaceId, user, "subject.update", "Subject", Id(subject.Id), subject.Name, details);
        }

        await SaveUniqueAsync(db, "subject");
        return (await GetSubjectsAsync(user, includeArchived: true)).First(s => s.Id == subject.Id);
    }

    public async Task SetSubjectArchivedAsync(ClaimsPrincipal user, int id, bool archived)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var workspaceId = await GetWorkspaceIdAsync(db, user);
        var subject = await db.Subjects.FirstOrDefaultAsync(s => s.Id == id && s.WorkspaceId == workspaceId)
                      ?? throw Error(404, "The subject could not be found.");
        if (subject.IsArchived == archived) return;
        subject.IsArchived = archived;
        subject.UpdatedAtUtc = DateTime.UtcNow;
        WorkspaceAudit.Add(db, workspaceId, user, archived ? "subject.archive" : "subject.restore",
            "Subject", Id(id), subject.Name);
        await db.SaveChangesAsync();
    }

    // =============================================================== terms

    public async Task<List<TermItem>> GetTermsAsync(ClaimsPrincipal user, bool includeArchived)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var workspaceId = await GetWorkspaceIdAsync(db, user);
        var today = DateOnly.FromDateTime(WorkspaceTime.ToLocal(DateTime.UtcNow));

        return await db.AcademicTerms.AsNoTracking()
            .Where(t => t.WorkspaceId == workspaceId && (includeArchived || !t.IsArchived))
            .OrderBy(t => t.IsArchived).ThenByDescending(t => t.StartsOn).ThenBy(t => t.Name)
            .Select(t => new TermItem
            {
                Id = t.Id, Name = t.Name, StartsOn = t.StartsOn, EndsOn = t.EndsOn, IsArchived = t.IsArchived,
                IsCurrent = t.StartsOn <= today && today <= t.EndsOn,
                GroupCount = db.Groups.Count(g => g.TermId == t.Id)
            })
            .ToListAsync();
    }

    public async Task<TermItem> SaveTermAsync(ClaimsPrincipal user, int? id, SaveTermRequest request)
    {
        request.Name = (request.Name ?? string.Empty).Trim();
        Validate(request);
        var startsOn = request.StartsOn!.Value;
        var endsOn = request.EndsOn!.Value;

        await using var db = await contextFactory.CreateDbContextAsync();
        var workspaceId = await GetWorkspaceIdAsync(db, user);

        if (await db.AcademicTerms.AnyAsync(t => t.WorkspaceId == workspaceId && t.Name == request.Name && t.Id != id))
            throw Error(400, $"A term called \"{request.Name}\" already exists (it may be archived).");

        AcademicTerm term;
        if (id is null)
        {
            term = new AcademicTerm { WorkspaceId = workspaceId, Name = request.Name, StartsOn = startsOn, EndsOn = endsOn };
            db.AcademicTerms.Add(term);
            await SaveUniqueAsync(db, "term");
            WorkspaceAudit.Add(db, workspaceId, user, "term.create", "Term", Id(term.Id), term.Name, Dates(term));
        }
        else
        {
            term = await db.AcademicTerms.FirstOrDefaultAsync(t => t.Id == id && t.WorkspaceId == workspaceId)
                   ?? throw Error(404, "The term could not be found.");
            var before = Dates(term);
            var details = Changes(("name", term.Name, request.Name),
                ("dates", before, Dates(startsOn, endsOn)));
            term.Name = request.Name;
            term.StartsOn = startsOn;
            term.EndsOn = endsOn;
            term.UpdatedAtUtc = DateTime.UtcNow;
            if (details is not null)
                WorkspaceAudit.Add(db, workspaceId, user, "term.update", "Term", Id(term.Id), term.Name, details);
        }

        await SaveUniqueAsync(db, "term");
        return (await GetTermsAsync(user, includeArchived: true)).First(t => t.Id == term.Id);
    }

    public async Task SetTermArchivedAsync(ClaimsPrincipal user, int id, bool archived)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var workspaceId = await GetWorkspaceIdAsync(db, user);
        var term = await db.AcademicTerms.FirstOrDefaultAsync(t => t.Id == id && t.WorkspaceId == workspaceId)
                   ?? throw Error(404, "The term could not be found.");
        if (term.IsArchived == archived) return;
        term.IsArchived = archived;
        term.UpdatedAtUtc = DateTime.UtcNow;
        WorkspaceAudit.Add(db, workspaceId, user, archived ? "term.archive" : "term.restore", "Term", Id(id), term.Name);
        await db.SaveChangesAsync();
    }

    // =============================================================== staff

    // Every assistant active in at least one group of the workspace, with
    // those groups. Assistants work per group; this is the one place that
    // shows them all.
    public async Task<List<StaffMemberItem>> GetStaffAsync(ClaimsPrincipal user)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var workspaceId = await GetWorkspaceIdAsync(db, user);
        return await LoadStaffAsync(db, workspaceId);
    }

    private static async Task<List<StaffMemberItem>> LoadStaffAsync(ApplicationDbContext db, int workspaceId)
    {
        var rows = await db.GroupMembers.AsNoTracking()
            .Where(m => m.Group.WorkspaceId == workspaceId &&
                        m.Role == GroupRole.Assistant &&
                        m.Status == GroupMemberStatus.Active)
            .Select(m => new
            {
                m.UserId, m.User.FullName, m.User.Email,
                m.GroupId, GroupName = m.Group.Name, m.Group.IsArchived, m.JoinedAtUtc
            })
            .ToListAsync();

        var staff = rows
            .GroupBy(r => r.UserId)
            .Select(g => new StaffMemberItem
            {
                UserId = g.Key,
                Name = string.IsNullOrWhiteSpace(g.First().FullName) ? g.First().Email ?? "Assistant" : g.First().FullName,
                Email = g.First().Email,
                Groups = g.OrderBy(r => r.IsArchived).ThenBy(r => r.GroupName)
                    .Select(r => new StaffGroupItem
                    {
                        GroupId = r.GroupId, GroupName = r.GroupName, IsArchived = r.IsArchived,
                        JoinedAtUtc = DateTime.SpecifyKind(r.JoinedAtUtc, DateTimeKind.Utc)
                    }).ToList()
            })
            .ToList();

        await AddFreeOrganizationAssistantsAsync(db, workspaceId, staff);

        return staff.OrderBy(s => s.Name).ToList();
    }

    // An organization's teacher may also give a group to any of its
    // assistants who isn't helping another teacher.
    private static async Task AddFreeOrganizationAssistantsAsync(
        ApplicationDbContext db, int workspaceId, List<StaffMemberItem> staff)
    {
        var organizationId = await db.Workspaces
            .Where(w => w.Id == workspaceId)
            .Select(w => w.OrganizationId)
            .FirstOrDefaultAsync();

        if (organizationId is null) return;

        var listed = staff.Select(s => s.UserId).ToList();
        var free = await db.OrganizationMembers.AsNoTracking()
            .Where(m => m.OrganizationId == organizationId &&
                        m.Kind == OrganizationMemberKind.Assistant && m.IsActive &&
                        !listed.Contains(m.UserId) &&
                        !db.GroupMembers.Any(g => g.UserId == m.UserId && g.Role == GroupRole.Assistant &&
                                                  g.Status == GroupMemberStatus.Active && !g.Group.IsArchived &&
                                                  g.Group.WorkspaceId != workspaceId))
            .Select(m => new { m.UserId, m.User.FullName, m.User.Email })
            .ToListAsync();

        staff.AddRange(free.Select(m => new StaffMemberItem
        {
            UserId = m.UserId,
            Name = string.IsNullOrWhiteSpace(m.FullName) ? m.Email ?? "Assistant" : m.FullName,
            Email = m.Email,
            Groups = []
        }));
    }

    public async Task AssignStaffAsync(ClaimsPrincipal user, AssignStaffRequest request)
    {
        Validate(request);
        await using (var db = await contextFactory.CreateDbContextAsync())
        {
            var workspaceId = await GetWorkspaceIdAsync(db, user);
            await RequireGroupAsync(db, workspaceId, request.GroupId);
        }

        try
        {
            // Same rules as the Members tab: Assistant role, not banned, open group.
            var added = await groups.AddMemberAsync(user, request.GroupId, new AddGroupMemberRequest
            {
                UserId = string.IsNullOrWhiteSpace(request.UserId) ? null : request.UserId.Trim(),
                Email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim(),
                Role = GroupRole.Assistant
            });
            if (!added) throw Error(404, "The group could not be found.");
        }
        catch (ValidationException exception) { throw Error(400, exception.Message); }
        catch (UnauthorizedAccessException) { throw Error(403, "Only the group's teacher can add assistants."); }
    }

    public async Task UnassignStaffAsync(ClaimsPrincipal user, int groupId, string assistantUserId)
    {
        int workspaceId;
        await using (var db = await contextFactory.CreateDbContextAsync())
        {
            workspaceId = await GetWorkspaceIdAsync(db, user);
            await RequireGroupAsync(db, workspaceId, groupId);
        }

        if (!await groups.ApplyActionAsync(user, groupId, assistantUserId, GroupMemberAction.Remove))
            throw Error(400, "This assistant could not be removed from the group. It may be archived; reload the page.");

        // No longer every group, so new ones must not add them back.
        await using var claims = await contextFactory.CreateDbContextAsync();
        var value = Id(workspaceId);
        await claims.UserClaims
            .Where(c => c.UserId == assistantUserId && c.ClaimType == StaffClaims.AllGroups && c.ClaimValue == value)
            .ExecuteDeleteAsync();
    }

    private static async Task RequireGroupAsync(ApplicationDbContext db, int workspaceId, int groupId)
    {
        if (!await db.Groups.AnyAsync(g => g.Id == groupId && g.WorkspaceId == workspaceId))
            throw Error(404, "The group could not be found in your workspace.");
    }

    // What the create-group and group-settings forms list.
    public async Task<GroupFormOptions> GetGroupFormOptionsAsync(ClaimsPrincipal user)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var workspaceId = await GetWorkspaceIdAsync(db, user);

        return new GroupFormOptions
        {
            Subjects = await GetSubjectsAsync(user, includeArchived: true),
            Terms = await GetTermsAsync(user, includeArchived: true),
            Assistants = await LoadStaffAsync(db, workspaceId),
            FromOrganization = await db.Workspaces.AnyAsync(w => w.Id == workspaceId && w.OrganizationId != null)
        };
    }

    // =============================================================== audit

    public async Task<WorkspaceAuditListResponse> GetAuditAsync(ClaimsPrincipal user,
        string? search, string? targetType, int page)
    {
        CheckPage(page);
        search = CheckSearch(search);
        await using var db = await contextFactory.CreateDbContextAsync();
        var workspaceId = await GetWorkspaceIdAsync(db, user);

        var all = db.WorkspaceAuditEntries.AsNoTracking().Where(a => a.WorkspaceId == workspaceId);
        var query = all;

        if (!string.IsNullOrWhiteSpace(targetType))
            query = query.Where(a => a.TargetType == targetType);

        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(a =>
                a.Action.Contains(search) ||
                (a.TargetName != null && a.TargetName.Contains(search)) ||
                (a.Details != null && a.Details.Contains(search)) ||
                db.Users.Any(u => u.Id == a.ActorUserId &&
                                  (u.FullName.Contains(search) || (u.Email != null && u.Email.Contains(search)))));

        var count = await query.CountAsync();
        var items = await query
            .OrderByDescending(a => a.Id)
            .Skip((page - 1) * AuditPageSize).Take(AuditPageSize)
            .Select(a => new WorkspaceAuditItem
            {
                Id = a.Id, CreatedAtUtc = a.CreatedAtUtc, Action = a.Action, TargetType = a.TargetType,
                TargetId = a.TargetId, TargetName = a.TargetName, Details = a.Details,
                ActorName = db.Users.Where(u => u.Id == a.ActorUserId).Select(u => u.FullName).FirstOrDefault() ?? "",
                ActorEmail = db.Users.Where(u => u.Id == a.ActorUserId).Select(u => u.Email).FirstOrDefault()
            })
            .ToListAsync();

        foreach (var item in items)
        {
            item.CreatedAtUtc = DateTime.SpecifyKind(item.CreatedAtUtc, DateTimeKind.Utc);
            if (string.IsNullOrWhiteSpace(item.ActorName)) item.ActorName = item.ActorEmail ?? "Deleted account";
        }

        return new WorkspaceAuditListResponse
        {
            Items = items, TotalCount = count, Page = page, PageSize = AuditPageSize,
            TargetTypes = await all.Select(a => a.TargetType).Distinct().OrderBy(t => t).ToListAsync()
        };
    }

    // ============================================================ archive

    // Every archived record of the workspace in one list, newest change
    // first, filtered in memory (a workspace has hundreds, not millions).
    public async Task<ArchivedRecordsResponse> GetArchivedAsync(ClaimsPrincipal user,
        string? search, string? type, int page)
    {
        CheckPage(page);
        search = CheckSearch(search);
        if (!string.IsNullOrWhiteSpace(type) && !ArchivedRecordType.All.Contains(type))
            throw Error(400, "Unknown record type.");

        await using var db = await contextFactory.CreateDbContextAsync();
        var workspaceId = await GetWorkspaceIdAsync(db, user);
        const int cap = 1000;
        var all = new List<ArchivedRecordItem>();

        all.AddRange(await db.Students.AsNoTracking()
            .Where(s => s.WorkspaceId == workspaceId && s.IsArchived)
            .OrderByDescending(s => s.UpdatedAtUtc).Take(cap)
            .Select(s => new ArchivedRecordItem
            {
                Type = ArchivedRecordType.Student, Id = s.Id, Title = s.FullName, Detail = "Code " + s.StudentCode,
                ChangedAtUtc = s.UpdatedAtUtc ?? s.CreatedAtUtc, Link = "/students/" + s.Id
            }).ToListAsync());

        all.AddRange(await db.Groups.AsNoTracking()
            .Where(g => g.WorkspaceId == workspaceId && g.IsArchived)
            .OrderByDescending(g => g.UpdatedAtUtc).Take(cap)
            .Select(g => new ArchivedRecordItem
            {
                Type = ArchivedRecordType.Group, Id = g.Id, Title = g.Name,
                Detail = g.Subject != null ? g.Subject.Name : null,
                ChangedAtUtc = g.UpdatedAtUtc ?? g.CreatedAtUtc, Link = "/groups/" + g.Id + "/settings"
            }).ToListAsync());

        all.AddRange(await db.Lessons.AsNoTracking()
            .Where(l => l.WorkspaceId == workspaceId && l.IsArchived)
            .OrderByDescending(l => l.UpdatedAtUtc).Take(cap)
            .Select(l => new ArchivedRecordItem
            {
                Type = ArchivedRecordType.Lesson, Id = l.Id, Title = l.Title,
                Detail = l.Group != null ? l.Group.Name : "All groups",
                ChangedAtUtc = l.UpdatedAtUtc ?? l.CreatedAtUtc
            }).ToListAsync());

        all.AddRange(await db.Assignments.AsNoTracking()
            .Where(a => a.WorkspaceId == workspaceId && a.IsArchived)
            .OrderByDescending(a => a.UpdatedAtUtc).Take(cap)
            .Select(a => new ArchivedRecordItem
            {
                Type = ArchivedRecordType.Assignment, Id = a.Id, Title = a.Title,
                Detail = a.Group != null ? a.Group.Name : "All groups",
                ChangedAtUtc = a.UpdatedAtUtc ?? a.CreatedAtUtc
            }).ToListAsync());

        all.AddRange(await db.Quizzes.AsNoTracking()
            .Where(q => q.WorkspaceId == workspaceId && q.IsArchived)
            .OrderByDescending(q => q.UpdatedAtUtc).Take(cap)
            .Select(q => new ArchivedRecordItem
            {
                Type = ArchivedRecordType.Quiz, Id = q.Id, Title = q.Title,
                Detail = q.Group != null ? q.Group.Name : "All groups",
                ChangedAtUtc = q.UpdatedAtUtc ?? q.CreatedAtUtc
            }).ToListAsync());

        all.AddRange(await db.Announcements.AsNoTracking()
            .Where(a => a.WorkspaceId == workspaceId && a.IsArchived)
            .OrderByDescending(a => a.UpdatedAtUtc).Take(cap)
            .Select(a => new ArchivedRecordItem
            {
                Type = ArchivedRecordType.Announcement, Id = a.Id, Title = a.Title,
                Detail = a.Group != null ? a.Group.Name : "All groups",
                ChangedAtUtc = a.UpdatedAtUtc
            }).ToListAsync());

        all.AddRange(await db.Subjects.AsNoTracking()
            .Where(s => s.WorkspaceId == workspaceId && s.IsArchived)
            .Select(s => new ArchivedRecordItem
            {
                Type = ArchivedRecordType.Subject, Id = s.Id, Title = s.Name, Detail = s.Code,
                ChangedAtUtc = s.UpdatedAtUtc ?? s.CreatedAtUtc, Link = "/subjects"
            }).ToListAsync());

        var terms = await db.AcademicTerms.AsNoTracking()
            .Where(t => t.WorkspaceId == workspaceId && t.IsArchived)
            .ToListAsync();
        all.AddRange(terms.Select(t => new ArchivedRecordItem
        {
            Type = ArchivedRecordType.Term, Id = t.Id, Title = t.Name, Detail = Dates(t),
            ChangedAtUtc = t.UpdatedAtUtc ?? t.CreatedAtUtc, Link = "/terms"
        }));

        var counts = all.GroupBy(r => r.Type).ToDictionary(g => g.Key, g => g.Count());

        IEnumerable<ArchivedRecordItem> filtered = all;
        if (!string.IsNullOrWhiteSpace(type))
            filtered = filtered.Where(r => r.Type == type);
        if (!string.IsNullOrWhiteSpace(search))
            filtered = filtered.Where(r =>
                r.Title.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                (r.Detail?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false));

        var list = filtered.OrderByDescending(r => r.ChangedAtUtc).ThenBy(r => r.Title).ToList();
        foreach (var r in list)
            r.ChangedAtUtc = r.ChangedAtUtc is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null;

        return new ArchivedRecordsResponse
        {
            Items = list.Skip((page - 1) * ArchivePageSize).Take(ArchivePageSize).ToList(),
            TotalCount = list.Count, Page = page, PageSize = ArchivePageSize, Counts = counts
        };
    }

    public async Task RestoreAsync(ClaimsPrincipal user, string type, int id)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var workspaceId = await GetWorkspaceIdAsync(db, user);
        var now = DateTime.UtcNow;
        string title;

        switch (type)
        {
            case ArchivedRecordType.Student:
            {
                var s = await Find(db.Students.Where(x => x.WorkspaceId == workspaceId && x.Id == id && x.IsArchived));
                s.IsArchived = false;
                // Moves the version token, so an edit page open elsewhere reloads first.
                s.UpdatedAtUtc = s.UpdatedAtUtc is { } previous && now <= previous ? previous.AddTicks(1) : now;
                title = s.FullName;
                break;
            }
            case ArchivedRecordType.Group:
            {
                var g = await Find(db.Groups.Where(x => x.WorkspaceId == workspaceId && x.Id == id && x.IsArchived));
                g.IsArchived = false;
                g.UpdatedAtUtc = now;
                title = g.Name;
                break;
            }
            case ArchivedRecordType.Lesson:
            {
                var l = await Find(db.Lessons.Where(x => x.WorkspaceId == workspaceId && x.Id == id && x.IsArchived));
                l.IsArchived = false;
                l.UpdatedAtUtc = now;
                title = l.Title;
                break;
            }
            case ArchivedRecordType.Assignment:
            {
                var a = await Find(db.Assignments.Where(x => x.WorkspaceId == workspaceId && x.Id == id && x.IsArchived));
                a.IsArchived = false;
                a.UpdatedAtUtc = now;
                title = a.Title;
                break;
            }
            case ArchivedRecordType.Quiz:
            {
                var q = await Find(db.Quizzes.Where(x => x.WorkspaceId == workspaceId && x.Id == id && x.IsArchived));
                q.IsArchived = false;
                q.UpdatedAtUtc = now;
                title = q.Title;
                break;
            }
            case ArchivedRecordType.Announcement:
            {
                var a = await Find(db.Announcements.Where(x => x.WorkspaceId == workspaceId && x.Id == id && x.IsArchived));
                a.IsArchived = false;
                a.UpdatedAtUtc = now;
                title = a.Title;
                break;
            }
            case ArchivedRecordType.Subject:
            {
                var s = await Find(db.Subjects.Where(x => x.WorkspaceId == workspaceId && x.Id == id && x.IsArchived));
                s.IsArchived = false;
                s.UpdatedAtUtc = now;
                title = s.Name;
                break;
            }
            case ArchivedRecordType.Term:
            {
                var t = await Find(db.AcademicTerms.Where(x => x.WorkspaceId == workspaceId && x.Id == id && x.IsArchived));
                t.IsArchived = false;
                t.UpdatedAtUtc = now;
                title = t.Name;
                break;
            }
            default:
                throw Error(400, "Unknown record type.");
        }

        WorkspaceAudit.Add(db, workspaceId, user, type.ToLowerInvariant() + ".restore", type, Id(id), title,
            "Restored from Archived records");
        await db.SaveChangesAsync();
    }

    private static async Task<T> Find<T>(IQueryable<T> query) =>
        await query.FirstOrDefaultAsync()
        ?? throw Error(404, "This record is not archived any more, or it could not be found. Reload the list.");

    // ============================================================= helpers

    // Same rule as the student and group screens: the active teacher who
    // owns the workspace.
    private static async Task<int> GetWorkspaceIdAsync(ApplicationDbContext db, ClaimsPrincipal user)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(userId))
            throw Error(401, "Your session has expired. Please sign in again.");
        if (!user.IsInRole(AppRoles.Teacher))
            throw Error(403, "Only teachers can manage the workspace.");

        var id = await db.Workspaces.AsNoTracking()
            .Where(w => w.IsActive && w.OwnerUserId == userId &&
                        w.Members.Any(m => m.UserId == userId && m.IsActive))
            .OrderBy(w => w.Id).Select(w => (int?)w.Id).FirstOrDefaultAsync();

        return id ?? throw Error(403, "An active teacher workspace is required.");
    }

    private static void Validate(object request)
    {
        var results = new List<ValidationResult>();
        if (!Validator.TryValidateObject(request, new ValidationContext(request), results, true))
            throw Error(400, string.Join(" ", results.Select(r => r.ErrorMessage)));
    }

    private static async Task SaveUniqueAsync(ApplicationDbContext db, string what)
    {
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            throw Error(400, $"A {what} with that name already exists.");
        }
    }

    private static void CheckPage(int page)
    {
        if (page < 1 || page > 100000) throw Error(400, "The page number is invalid.");
    }

    private static string? CheckSearch(string? search)
    {
        search = search?.Trim();
        if (search?.Length > 100) throw Error(400, "Search must be 100 characters or fewer.");
        return search;
    }

    private static string? Changes(params (string Field, string? Before, string? After)[] fields)
    {
        var changed = fields.Where(f => f.Before != f.After)
            .Select(f => $"{f.Field} \"{f.Before}\" → \"{f.After}\"").ToList();
        return changed.Count == 0 ? null : string.Join("; ", changed);
    }

    private static string Dates(AcademicTerm term) => Dates(term.StartsOn, term.EndsOn);

    private static string Dates(DateOnly startsOn, DateOnly endsOn) =>
        startsOn.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) + " – " +
        endsOn.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    private static WorkspaceOperationException Error(int status, string message) => new(status, message);
}

using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public class ComplaintService
{
    private const int PageSize = 20;

    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;
    private readonly NotificationService _notifications;
    private readonly ILogger<ComplaintService> _logger;

    public ComplaintService(
        IDbContextFactory<ApplicationDbContext> contextFactory,
        NotificationService notifications,
        ILogger<ComplaintService> logger)
    {
        _contextFactory = contextFactory;
        _notifications = notifications;
        _logger = logger;
    }

    private sealed record Access(string UserId, string Role, int? WorkspaceId)
    {
        public bool IsTeacher => Role == AppRoles.Teacher;
    }

    private sealed record Lookup(
        Dictionary<string, string> Names,
        Dictionary<string, string> Roles,
        Dictionary<string, string> StudentNames);

    public async Task<ComplaintListResponse> GetComplaintsAsync(
        ClaimsPrincipal user,
        ComplaintStatus? status,
        int page,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var access = await GetAccessAsync(context, user);

        page = Math.Max(1, page);

        var visible = Visible(context, access).AsNoTracking();

        var pendingCount = await visible.CountAsync(
            c => c.Status == ComplaintStatus.Open ||
                 c.Status == ComplaintStatus.InReview,
            cancellationToken);

        var filtered = status is null
            ? visible
            : visible.Where(c => c.Status == status);

        var totalCount = await filtered.CountAsync(cancellationToken);

        var rows = await filtered
            .OrderByDescending(c => c.CreatedAtUtc)
            .ThenByDescending(c => c.Id)
            .Skip((page - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync(cancellationToken);

        var lookup = await LoadLookupAsync(context, rows, cancellationToken);

        return new ComplaintListResponse
        {
            Items = rows.Select(c => new ComplaintItem
            {
                Id = c.Id,
                Subject = c.Subject,
                Status = c.Status,
                SubmittedByName = Name(lookup, c.SubmittedByUserId),
                SubmittedByRole = Role(lookup, c.SubmittedByUserId),
                RecipientName = Name(lookup, c.RecipientUserId),
                AboutStudentName = StudentName(lookup, c.AboutStudentUserId),
                CreatedAtUtc = c.CreatedAtUtc,
                IsMine = c.SubmittedByUserId == access.UserId
            }).ToList(),
            TotalCount = totalCount,
            Page = page,
            PageSize = PageSize,
            PendingCount = pendingCount
        };
    }

    public async Task<ComplaintDetails?> GetComplaintAsync(
        ClaimsPrincipal user,
        int id,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var access = await GetAccessAsync(context, user);

        return await LoadDetailsAsync(context, access, id, cancellationToken);
    }

    // Parents and students a teacher can address a complaint to.
    public async Task<List<ConversationRecipient>> GetRecipientsAsync(
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var access = await GetAccessAsync(context, user);

        if (!access.IsTeacher)
        {
            throw new UnauthorizedAccessException();
        }

        return await ConversationService.LoadRecipientsAsync(
            context, access.WorkspaceId!.Value, cancellationToken);
    }

    public async Task<ComplaintDetails> SubmitComplaintAsync(
        ClaimsPrincipal user,
        SubmitComplaintRequest request,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var access = await GetAccessAsync(context, user);

        var subject = Required(
            request.Subject, "Subject", ComplaintLimits.MaxSubjectLength);
        var description = Required(
            request.Description, "Description", ComplaintLimits.MaxDescriptionLength);

        int workspaceId;
        string recipientId;
        string? aboutStudentId = null;

        if (access.IsTeacher)
        {
            workspaceId = access.WorkspaceId!.Value;
            recipientId = request.RecipientUserId ?? string.Empty;

            var recipients = await ConversationService.LoadRecipientsAsync(
                context, workspaceId, cancellationToken);

            if (!recipients.Any(r =>
                    r.UserId == recipientId && r.Role == AppRoles.Parent))
            {
                throw new ValidationException(
                    "Choose a parent from your workspace.");
            }

            if (!string.IsNullOrWhiteSpace(request.AboutStudentUserId))
            {
                aboutStudentId = request.AboutStudentUserId;

                var isStudent = recipients.Any(r =>
                    r.UserId == aboutStudentId && r.Role == AppRoles.Student);

                var isLinked = await context.Users.AnyAsync(
                    u => u.Id == aboutStudentId &&
                         u.ParentUserId == recipientId &&
                         u.ParentLinkStatus == ParentLinks.Confirmed,
                    cancellationToken);

                if (!isStudent || !isLinked)
                {
                    throw new ValidationException(
                        "The selected student is not linked to this parent.");
                }
            }
        }
        else
        {
            (workspaceId, recipientId) =
                await FindTeacherAsync(context, access, cancellationToken);
        }

        var complaint = new Complaint
        {
            WorkspaceId = workspaceId,
            SubmittedByUserId = access.UserId,
            RecipientUserId = recipientId,
            AboutStudentUserId = aboutStudentId,
            Subject = subject,
            Description = description,
            Status = ComplaintStatus.Open
        };

        context.Complaints.Add(complaint);
        await context.SaveChangesAsync(cancellationToken);

        var submitterName = (await GetNamesAsync(
            context, [access.UserId], cancellationToken))
            .GetValueOrDefault(access.UserId, "Someone");

        await NotifyAsync(
            workspaceId,
            recipientId,
            "New complaint",
            $"{submitterName}: \"{subject}\"",
            complaint.Id);

        return (await LoadDetailsAsync(
            context, access, complaint.Id, cancellationToken))!;
    }

    public async Task<ComplaintDetails?> UpdateStatusAsync(
        ClaimsPrincipal user,
        int id,
        UpdateComplaintStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var access = await GetAccessAsync(context, user);

        if (!access.IsTeacher)
        {
            throw new UnauthorizedAccessException();
        }

        if (!Enum.IsDefined(request.Status))
        {
            throw new ValidationException("The status is not valid.");
        }

        var complaint = await context.Complaints.FirstOrDefaultAsync(
            c => c.Id == id && c.WorkspaceId == access.WorkspaceId,
            cancellationToken);

        if (complaint is null)
        {
            return null;
        }

        var note = string.IsNullOrWhiteSpace(request.ResolutionNote)
            ? null
            : request.ResolutionNote.Trim();

        if (note is not null && note.Length > ComplaintLimits.MaxResolutionLength)
        {
            throw new ValidationException(
                $"The note must be {ComplaintLimits.MaxResolutionLength} characters or fewer.");
        }

        var isFinal = request.Status is
            ComplaintStatus.Resolved or ComplaintStatus.Rejected;

        if (isFinal && note is null)
        {
            throw new ValidationException(
                "Add a resolution note before resolving or rejecting a complaint.");
        }

        var oldStatus = complaint.Status;
        var now = DateTime.UtcNow;

        complaint.Status = request.Status;
        complaint.ResolutionNote = note;
        complaint.UpdatedAtUtc = now;
        complaint.ResolvedByUserId = isFinal ? access.UserId : null;
        complaint.ResolvedAtUtc = isFinal ? now : null;

        await context.SaveChangesAsync(cancellationToken);

        if (oldStatus != request.Status)
        {
            var parties = new[]
                {
                    complaint.SubmittedByUserId,
                    complaint.RecipientUserId
                }
                .Where(userId => userId != access.UserId)
                .Distinct();

            foreach (var userId in parties)
            {
                await NotifyAsync(
                    complaint.WorkspaceId,
                    userId,
                    "Complaint updated",
                    $"\"{complaint.Subject}\" is now {StatusLabel(request.Status)}.",
                    complaint.Id);
            }
        }

        return await LoadDetailsAsync(context, access, id, cancellationToken);
    }

    private async Task<ComplaintDetails?> LoadDetailsAsync(
        ApplicationDbContext context,
        Access access,
        int id,
        CancellationToken cancellationToken)
    {
        var complaint = await Visible(context, access)
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

        if (complaint is null)
        {
            return null;
        }

        var lookup = await LoadLookupAsync(
            context, [complaint], cancellationToken);

        return new ComplaintDetails
        {
            Id = complaint.Id,
            Subject = complaint.Subject,
            Description = complaint.Description,
            Status = complaint.Status,
            SubmittedByName = Name(lookup, complaint.SubmittedByUserId),
            SubmittedByRole = Role(lookup, complaint.SubmittedByUserId),
            RecipientName = Name(lookup, complaint.RecipientUserId),
            AboutStudentName = StudentName(lookup, complaint.AboutStudentUserId),
            CreatedAtUtc = complaint.CreatedAtUtc,
            ResolutionNote = complaint.ResolutionNote,
            ResolvedByName = complaint.ResolvedByUserId is null
                ? null
                : Name(lookup, complaint.ResolvedByUserId),
            ResolvedAtUtc = complaint.ResolvedAtUtc,
            CanManage = access.IsTeacher
        };
    }

    private static async Task<(int WorkspaceId, string TeacherUserId)>
        FindTeacherAsync(
            ApplicationDbContext context,
            Access access,
            CancellationToken cancellationToken)
    {
        int? workspaceId;

        if (access.Role == AppRoles.Student)
        {
            workspaceId = await context.Students
                .Where(s => s.UserId == access.UserId && !s.IsArchived)
                .OrderBy(s => s.WorkspaceId)
                .Select(s => (int?)s.WorkspaceId)
                .FirstOrDefaultAsync(cancellationToken);
        }
        else
        {
            var childIds = context.Users
                .Where(u => u.ParentUserId == access.UserId &&
                            u.ParentLinkStatus == ParentLinks.Confirmed)
                .Select(u => u.Id);

            workspaceId = await context.Students
                .Where(s => s.UserId != null &&
                            childIds.Contains(s.UserId) &&
                            !s.IsArchived)
                .OrderBy(s => s.WorkspaceId)
                .Select(s => (int?)s.WorkspaceId)
                .FirstOrDefaultAsync(cancellationToken);
        }

        var ownerId = workspaceId is null
            ? null
            : await context.Workspaces
                .Where(w => w.Id == workspaceId && w.IsActive)
                .Select(w => w.OwnerUserId)
                .FirstOrDefaultAsync(cancellationToken);

        if (workspaceId is null || string.IsNullOrWhiteSpace(ownerId))
        {
            throw new ValidationException(
                "No teacher was found for your account.");
        }

        return (workspaceId.Value, ownerId);
    }

    private async Task NotifyAsync(
        int workspaceId,
        string recipientUserId,
        string title,
        string message,
        int complaintId)
    {
        try
        {
            await _notifications.CreateAsync(
                workspaceId,
                recipientUserId,
                NotificationType.Complaint,
                title,
                message,
                $"/complaints/{complaintId}");
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Could not create a notification for complaint {ComplaintId}.",
                complaintId);
        }
    }

    private static IQueryable<Complaint> Visible(
        ApplicationDbContext context,
        Access access)
    {
        return access.IsTeacher
            ? context.Complaints.Where(c => c.WorkspaceId == access.WorkspaceId)
            : context.Complaints.Where(c =>
                c.SubmittedByUserId == access.UserId ||
                c.RecipientUserId == access.UserId);
    }

    private static async Task<Lookup> LoadLookupAsync(
        ApplicationDbContext context,
        List<Complaint> complaints,
        CancellationToken cancellationToken)
    {
        var userIds = complaints
            .SelectMany(c => new[]
            {
                c.SubmittedByUserId,
                c.RecipientUserId,
                c.ResolvedByUserId
            })
            .Where(id => id is not null)
            .Select(id => id!)
            .Distinct()
            .ToList();

        var studentIds = complaints
            .Where(c => c.AboutStudentUserId is not null)
            .Select(c => c.AboutStudentUserId!)
            .Distinct()
            .ToList();

        var names = await GetNamesAsync(context, userIds, cancellationToken);

        var roleRows = await (
            from ur in context.UserRoles
            join r in context.Roles on ur.RoleId equals r.Id
            where userIds.Contains(ur.UserId)
            select new { ur.UserId, RoleName = r.Name })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var roles = roleRows
            .Where(r => r.RoleName is not null)
            .GroupBy(r => r.UserId)
            .ToDictionary(g => g.Key, g => g.First().RoleName!);

        var studentRows = await context.Students
            .AsNoTracking()
            .Where(s => s.UserId != null && studentIds.Contains(s.UserId))
            .Select(s => new { UserId = s.UserId!, s.FullName })
            .ToListAsync(cancellationToken);

        var studentNames = studentRows
            .GroupBy(s => s.UserId)
            .ToDictionary(g => g.Key, g => g.First().FullName);

        return new Lookup(names, roles, studentNames);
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

    private static string Name(Lookup lookup, string userId) =>
        lookup.Names.GetValueOrDefault(userId, "Unknown user");

    private static string Role(Lookup lookup, string userId) =>
        lookup.Roles.GetValueOrDefault(userId, "User");

    private static string? StudentName(Lookup lookup, string? studentUserId)
    {
        if (studentUserId is null)
        {
            return null;
        }

        return lookup.StudentNames.TryGetValue(studentUserId, out var name)
            ? name
            : lookup.Names.GetValueOrDefault(studentUserId, "Unknown student");
    }

    private static string StatusLabel(ComplaintStatus status) => status switch
    {
        ComplaintStatus.Open => "open",
        ComplaintStatus.InReview => "in review",
        ComplaintStatus.Resolved => "resolved",
        ComplaintStatus.Rejected => "rejected",
        _ => status.ToString()
    };

    private static string Required(string? value, string field, int maxLength)
    {
        var text = value?.Trim() ?? string.Empty;

        if (text.Length == 0)
        {
            throw new ValidationException($"{field} is required.");
        }

        if (text.Length > maxLength)
        {
            throw new ValidationException(
                $"{field} must be {maxLength} characters or fewer.");
        }

        return text;
    }

    // Teachers manage complaints of their workspace. Students and parents
    // only see complaints they sent or received. Assistants are not
    // supported until Sherif defines assistant memberships.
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

        if (user.IsInRole(AppRoles.Student))
        {
            return new Access(userId, AppRoles.Student, null);
        }

        if (user.IsInRole(AppRoles.Parent))
        {
            return new Access(userId, AppRoles.Parent, null);
        }

        if (!user.IsInRole(AppRoles.Teacher))
        {
            throw new UnauthorizedAccessException();
        }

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
                "No accessible workspace was found."));
    }
}
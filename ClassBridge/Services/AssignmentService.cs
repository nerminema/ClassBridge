using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Pages;
using System.Text.RegularExpressions;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public sealed class AssignmentService
{
    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;

    private readonly TeacherGoogle _google;

    public AssignmentService(TeacherGoogle google,
        IDbContextFactory<ApplicationDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
        _google = google;
    }

    public async Task<AssignmentListResponse> GetAssignmentsAsync(
        ClaimsPrincipal user,
        string? search,
        int page = 1,
        int? groupId = null)
    {
        const int pageSize = 20;

        if (page < 1 || page > int.MaxValue / pageSize)
        {
            throw new ValidationException("Invalid page number.");
        }

        search = search?.Trim();

        if (search?.Length > 100)
        {
            throw new ValidationException(
                "Search text cannot exceed 100 characters.");
        }

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var scope = await StaffAccess.ResolveAsync(context, user);
        var workspaceId = scope.WorkspaceId;
        var all = scope.IsOwner;
        var groups = scope.GroupIds;

        var query = context.Assignments
            .AsNoTracking()
            .Where(assignment =>
                assignment.WorkspaceId == workspaceId &&
                !assignment.IsArchived &&
                (all || groups.Contains(assignment.GroupId ?? 0)));

        if (groupId is > 0)
        {
            var id = groupId.Value;
            query = query.Where(assignment => assignment.GroupId == id);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(assignment =>
                assignment.Title.Contains(search));
        }

        var totalCount = await query.CountAsync();

        var items = await query
            .OrderByDescending(assignment => assignment.DueAtUtc)
            .ThenBy(assignment => assignment.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(assignment => new AssignmentListItem
            {
                Id = assignment.Id,
                GroupId = assignment.GroupId,
                GroupName = assignment.Group != null
                    ? assignment.Group.Name
                    : null,
                Title = assignment.Title,
                DueAtUtc = assignment.DueAtUtc,
                MaxScore = assignment.MaxScore,
                IsPublished = assignment.IsPublished
            })
            .ToListAsync();

        return new AssignmentListResponse
        {
            Items = items,
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<AssignmentDetails?> GetAssignmentAsync(
        ClaimsPrincipal user,
        int id)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var scope = await StaffAccess.ResolveAsync(context, user);

        var assignment = await context.Assignments
            .AsNoTracking()
            .Include(item => item.Group)
            .Include(item => item.Materials)
            .FirstOrDefaultAsync(item =>
                item.Id == id &&
                item.WorkspaceId == scope.WorkspaceId &&
                !item.IsArchived);

        return assignment is null || !scope.Covers(assignment.GroupId)
            ? null
            : ToDetails(assignment);
    }

    public async Task<AssignmentDetails> CreateAssignmentAsync(
        ClaimsPrincipal user,
        SaveAssignmentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var scope = await StaffAccess.ResolveAsync(context, user);
        var workspaceId = scope.WorkspaceId;

        Validate(request);
        scope.EnsureCovers(NormalizeGroupId(request.GroupId));
        EnsureDueInFuture(request.DueAtUtc);

        await GroupAccess.EnsureGroupAsync(
            context,
            workspaceId,
            NormalizeGroupId(request.GroupId));

        await PrepareEbookAsync(context, workspaceId, request);

        var assignment = new Assignment
        {
            WorkspaceId = workspaceId,
            CreatedAtUtc = DateTime.UtcNow
        };

        await LinkForm(assignment, request, user);
        Apply(assignment, request);

        context.Assignments.Add(assignment);
        await context.SaveChangesAsync();

        return ToDetails(assignment);
    }

    public async Task<AssignmentDetails?> UpdateAssignmentAsync(
        ClaimsPrincipal user,
        int id,
        SaveAssignmentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var scope = await StaffAccess.ResolveAsync(context, user);
        var workspaceId = scope.WorkspaceId;

        Validate(request);

        var assignment = await context.Assignments
            .Include(item => item.Materials)
            .FirstOrDefaultAsync(item =>
                item.Id == id &&
                item.WorkspaceId == workspaceId &&
                !item.IsArchived);

        if (assignment is null || !scope.Covers(assignment.GroupId))
        {
            return null;
        }

        scope.EnsureCovers(NormalizeGroupId(request.GroupId));

        // An old assignment can be edited without moving its date, but a
        // new or changed date, or publishing a draft, needs a future date.
        var dueChanged = AsUtc(request.DueAtUtc) != assignment.DueAtUtc;
        var publishing = request.IsPublished && !assignment.IsPublished;

        if (dueChanged || publishing)
        {
            EnsureDueInFuture(request.DueAtUtc);
        }

        // An unchanged group may stay even if it was archived since.
        if (assignment.GroupId != NormalizeGroupId(request.GroupId))
        {
            await GroupAccess.EnsureGroupAsync(
                context,
                workspaceId,
                NormalizeGroupId(request.GroupId));
        }

        await PrepareEbookAsync(context, workspaceId, request);

        await LinkForm(assignment, request, user);
        Apply(assignment, request);
        assignment.UpdatedAtUtc = DateTime.UtcNow;

        await context.SaveChangesAsync();

        return ToDetails(assignment);
    }

    private async Task LinkForm(Assignment assignment, SaveAssignmentRequest input, ClaimsPrincipal user)
    {
        if (string.IsNullOrWhiteSpace(input.GoogleEditorUrl))
        {
            // Preserve the teacher marker after unlinking so legacy mappings cannot resume.
            assignment.GoogleFormId = null;
            return;
        }
        var match = Regex.Match(input.GoogleEditorUrl.Trim(),
            @"\Ahttps://docs\.google\.com/forms/(?:u/[0-9]+/)?d/([A-Za-z0-9_-]{1,256})/edit/?(?:[?#].*)?\z");
        if (!match.Success) throw new ValidationException("Paste the Google Forms editor URL ending in /edit.");
        var id = match.Groups[1].Value;
        var owner = user.FindFirstValue(ClaimTypes.NameIdentifier)!;

        // An assistant editing the homework keeps the form the teacher
        // linked; it stays read through the teacher's Google account.
        if (id == assignment.GoogleFormId && assignment.GoogleTeacherId is { } linkedBy && linkedBy != owner)
        {
            return;
        }
        FormsReader.Form form;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var connection = await _google.Open(owner, timeout.Token);
            form = await connection.Reader.GetForm(id, timeout.Token);
        }
        catch (Exception)
        {
            throw new ValidationException("Check your editor link and access, then reconnect under Settings → Google Forms.");
        }
        if (form.Settings?.EmailCollectionType != "VERIFIED")
            throw new ValidationException("In Google Forms set Collect email addresses to Verified.");
        if (string.IsNullOrEmpty(form.ResponderUri) || !FormsReader.Matches(form.ResponderUri, form.ResponderUri))
            throw new ValidationException("Publish the Google Form and check its responder link.");
        input.Instructions = AssignmentGoogleForm.Join(AssignmentGoogleForm.Split(input.Instructions).Text, form.ResponderUri);
        if (input.Instructions.Length > 4000)
            throw new ValidationException("Shorten the instructions to make room for the Google Form link.");
        assignment.GoogleFormId = id;
        assignment.GoogleTeacherId = owner;
    }

    // A homework done in an interactive ebook gets its max score from the
    // points on the chosen pages and cannot also be a Google Form.
    private static async Task PrepareEbookAsync(
        ApplicationDbContext context,
        int workspaceId,
        SaveAssignmentRequest request)
    {
        if (request.EbookId is not { } ebookId)
        {
            request.EbookPages = null;
            return;
        }

        var setup = await Ebooks.EbookService.HomeworkSetupAsync(
            context, workspaceId, ebookId, request.EbookPages,
            NormalizeGroupId(request.GroupId), request.IsPublished);

        request.MaxScore = setup.Max;
        request.EbookPages = setup.Pages;
    }

    private static void Validate(SaveAssignmentRequest request)
    {
        Validator.ValidateObject(
            request,
            new ValidationContext(request),
            validateAllProperties: true);
    }

    private static DateTime AsUtc(DateTime value) =>
        DateTime.SpecifyKind(value, DateTimeKind.Utc);

    // A minute of slack for clocks and the time it takes to submit the form.
    private static void EnsureDueInFuture(DateTime dueAtUtc)
    {
        if (AsUtc(dueAtUtc) <= DateTime.UtcNow.AddMinutes(-1))
        {
            throw new ValidationException(
                "This due date has already passed, so students would see " +
                "the homework as overdue straight away. Pick a time in the future.");
        }
    }

    private static void Apply(
        Assignment assignment,
        SaveAssignmentRequest request)
    {
        assignment.GroupId = NormalizeGroupId(request.GroupId);
        assignment.Title = request.Title.Trim();
        assignment.Instructions = (request.Instructions ?? string.Empty).Trim();

        // Dates are always stored as UTC.
        assignment.DueAtUtc = AsUtc(request.DueAtUtc);

        assignment.MaxScore = request.MaxScore;
        assignment.EbookId = request.EbookId;
        assignment.EbookPages = request.EbookId is null ? null : request.EbookPages;
        assignment.AllowLateSubmissions = request.AllowLateSubmissions;

        // A penalty only makes sense when late work is allowed.
        assignment.LatePenaltyPercent = request.AllowLateSubmissions
            ? request.LatePenaltyPercent
            : 0;

        assignment.IsPublished = request.IsPublished;
    }

    // Zero or less means "all students in the workspace".
    private static int? NormalizeGroupId(int? groupId) =>
        groupId is > 0 ? groupId : null;

    private static AssignmentDetails ToDetails(Assignment assignment)
    {
        return new AssignmentDetails
        {
            Id = assignment.Id,
            GroupId = assignment.GroupId,
            GroupName = assignment.Group?.Name,
            Title = assignment.Title,
            GoogleEditorUrl = assignment.GoogleFormId == null ? null :
                $"https://docs.google.com/forms/d/{assignment.GoogleFormId}/edit",
            Instructions = assignment.Instructions,
            DueAtUtc = assignment.DueAtUtc,
            MaxScore = assignment.MaxScore,
            EbookId = assignment.EbookId,
            EbookPages = assignment.EbookPages,
            AllowLateSubmissions = assignment.AllowLateSubmissions,
            LatePenaltyPercent = assignment.LatePenaltyPercent,
            IsPublished = assignment.IsPublished,
            Materials = assignment.Materials
                .OrderBy(material => material.UploadedAtUtc)
                .ThenBy(material => material.Id)
                .Select(material => new AssignmentMaterialItem
                {
                    Id = material.Id,
                    Title = material.Title,
                    FileName = material.FileName,
                    SizeBytes = material.SizeBytes
                })
                .ToList()
        };
    }
}
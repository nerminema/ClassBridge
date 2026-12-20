using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public sealed class LessonService
{
    private const int PageSize = 20;

    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;
    private readonly NotificationService _notifications;
    private readonly ILogger<LessonService> _logger;

    public LessonService(
        IDbContextFactory<ApplicationDbContext> contextFactory,
        NotificationService notifications,
        ILogger<LessonService> logger)
    {
        _contextFactory = contextFactory;
        _notifications = notifications;
        _logger = logger;
    }

    public async Task<LessonListResponse> GetLessonsAsync(
        ClaimsPrincipal user,
        string? search,
        int? groupId,
        int page = 1)
    {
        if (page < 1 || page > int.MaxValue / PageSize)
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

        var query = context.Lessons
            .AsNoTracking()
            .Where(lesson =>
                lesson.WorkspaceId == workspaceId &&
                !lesson.IsArchived &&
                (all || groups.Contains(lesson.GroupId ?? 0)));

        if (groupId is > 0)
        {
            var id = groupId.Value;
            query = query.Where(lesson => lesson.GroupId == id);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(lesson => lesson.Title.Contains(search));
        }

        var totalCount = await query.CountAsync();

        var items = await Project(
                query
                    .OrderByDescending(lesson => lesson.CreatedAtUtc)
                    .ThenByDescending(lesson => lesson.Id)
                    .Skip((page - 1) * PageSize)
                    .Take(PageSize))
            .ToListAsync();

        return new LessonListResponse
        {
            Items = items,
            TotalCount = totalCount,
            Page = page,
            PageSize = PageSize
        };
    }

    public async Task<LessonListItem?> GetLessonAsync(
        ClaimsPrincipal user,
        int id)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var scope = await StaffAccess.ResolveAsync(context, user);
        var item = await FindItemAsync(context, scope.WorkspaceId, id);

        return item is null || !scope.Covers(item.GroupId) ? null : item;
    }

    public async Task<LessonListItem> CreateLessonAsync(
        ClaimsPrincipal user,
        SaveLessonRequest request)
    {
        var input = Normalize(request);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var scope = await StaffAccess.ResolveAsync(context, user);
        var workspaceId = scope.WorkspaceId;

        // Assistants make lessons, and set their price, for their own groups.
        scope.EnsureCovers(input.GroupId);
        await GroupAccess.EnsureGroupAsync(context, workspaceId, input.GroupId);
        await ValidateSessionAsync(context, workspaceId, input);

        var lesson = new Lesson
        {
            WorkspaceId = workspaceId,
            GroupId = input.GroupId,
            SessionId = input.SessionId,
            Title = input.Title,
            Summary = input.Summary,
            PriceEgp = input.PriceEgp
        };

        context.Lessons.Add(lesson);
        await context.SaveChangesAsync();

        var item = await FindItemAsync(context, workspaceId, lesson.Id)
            ?? throw new InvalidOperationException(
                "The lesson could not be loaded after saving.");

        // A paid lesson is pushed to the group's students so they can buy it.
        if (item.EffectivePriceEgp > 0)
        {
            await NotifyPaidLessonAsync(context, workspaceId, item);
        }

        return item;
    }

    private async Task NotifyPaidLessonAsync(
        ApplicationDbContext context,
        int workspaceId,
        LessonListItem lesson)
    {
        var studentIds = await context.GroupMembers
            .AsNoTracking()
            .Where(member =>
                member.GroupId == lesson.GroupId &&
                member.Role == GroupRole.Student &&
                member.Status == GroupMemberStatus.Active)
            .Select(member => member.UserId)
            .ToListAsync();

        // A confirmed parent is told the lesson needs payment too.
        var parentLinks = await context.Users
            .AsNoTracking()
            .Where(user =>
                studentIds.Contains(user.Id) &&
                user.ParentUserId != null &&
                user.ParentLinkStatus == ParentLinks.Confirmed)
            .Select(user => new { Child = user.Id, Parent = user.ParentUserId!, user.FullName })
            .ToListAsync();

        foreach (var family in parentLinks.GroupBy(link => link.Parent))
        {
            try
            {
                var children = string.Join(", ", family.Select(link =>
                    string.IsNullOrWhiteSpace(link.FullName) ? "your child" : link.FullName));

                await _notifications.CreateAsync(
                    workspaceId,
                    family.Key,
                    NotificationType.Payment,
                    $"New lesson, payment required: {lesson.Title}",
                    $"{lesson.GroupName}: {children} can open this new lesson after paying " +
                    $"{lesson.EffectivePriceEgp:0.##} EGP.",
                    "/parent/payments");
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "Could not notify a parent about lesson {LessonId}.",
                    lesson.Id);
            }
        }

        foreach (var studentId in studentIds)
        {
            try
            {
                await _notifications.CreateAsync(
                    workspaceId,
                    studentId,
                    NotificationType.System,
                    $"New lesson: {lesson.Title}",
                    $"{lesson.GroupName}: a new lesson is available for " +
                    $"{lesson.EffectivePriceEgp:0.##} EGP.",
                    $"/student/lessons/{lesson.Id}");
            }
            catch (Exception exception)
            {
                // The lesson is saved; a failed notice must not undo it.
                _logger.LogWarning(
                    exception,
                    "Could not notify a student about lesson {LessonId}.",
                    lesson.Id);
            }
        }
    }

    // Returns null when the lesson is not found in the workspace.
    public async Task<LessonListItem?> UpdateLessonAsync(
        ClaimsPrincipal user,
        int id,
        SaveLessonRequest request)
    {
        var input = Normalize(request);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var scope = await StaffAccess.ResolveAsync(context, user);
        var workspaceId = scope.WorkspaceId;

        var lesson = await context.Lessons
            .FirstOrDefaultAsync(item =>
                item.Id == id &&
                item.WorkspaceId == workspaceId &&
                !item.IsArchived);

        if (lesson is null || !scope.Covers(lesson.GroupId))
        {
            return null;
        }

        scope.EnsureCovers(input.GroupId);

        // An unchanged group may stay even if it was archived since.
        if (lesson.GroupId != input.GroupId)
        {
            await GroupAccess.EnsureGroupAsync(
                context,
                workspaceId,
                input.GroupId);
        }

        await ValidateSessionAsync(context, workspaceId, input);

        lesson.GroupId = input.GroupId;
        lesson.SessionId = input.SessionId;
        lesson.Title = input.Title;
        lesson.Summary = input.Summary;
        lesson.PriceEgp = input.PriceEgp;
        lesson.UpdatedAtUtc = DateTime.UtcNow;

        await context.SaveChangesAsync();

        return await FindItemAsync(context, workspaceId, lesson.Id);
    }

    private static Task<LessonListItem?> FindItemAsync(
        ApplicationDbContext context,
        int workspaceId,
        int id)
    {
        return Project(
                context.Lessons
                    .AsNoTracking()
                    .Where(lesson =>
                        lesson.Id == id &&
                        lesson.WorkspaceId == workspaceId &&
                        !lesson.IsArchived))
            .FirstOrDefaultAsync();
    }

    private static IQueryable<LessonListItem> Project(
        IQueryable<Lesson> query)
    {
        return query.Select(lesson => new LessonListItem
        {
            Id = lesson.Id,
            GroupId = lesson.GroupId,
            GroupName = lesson.Group != null ? lesson.Group.Name : null,
            SessionId = lesson.SessionId,
            SessionTitle = lesson.Session != null
                ? lesson.Session.Title
                : null,
            SessionStartsAtUtc = lesson.Session != null
                ? lesson.Session.StartsAtUtc
                : (DateTime?)null,
            Title = lesson.Title,
            Summary = lesson.Summary,
            CreatedAtUtc = lesson.CreatedAtUtc,
            PriceEgp = lesson.PriceEgp,

            // Same rule as LessonPricing.EffectivePrice, inside the query.
            EffectivePriceEgp = lesson.PriceEgp
                ?? (lesson.Group != null &&
                    lesson.Group.BillingInterval == BillingInterval.PerLesson
                        ? lesson.Group.JoinFeeEgp
                        : 0m),
            BuyerCount = lesson.Payments
                .Where(payment =>
                    payment.Kind == GroupPaymentKind.Lesson &&
                    payment.Status == GroupPaymentStatus.Paid)
                .Select(payment => payment.StudentUserId)
                .Distinct()
                .Count(),
            Materials = lesson.Materials
                .OrderBy(material => material.UploadedAtUtc)
                .ThenBy(material => material.Id)
                .Select(material => new MaterialListItem
                {
                    Id = material.Id,
                    Title = material.Title,
                    FileName = material.FileName,
                    SizeBytes = material.SizeBytes,
                    IsPublished = material.IsPublished,
                    Qualities = material.Variants
                        .OrderByDescending(variant => variant.Height)
                        .Select(variant => variant.Label)
                        .ToList()
                })
                .ToList()
        });
    }

    private static SaveLessonRequest Normalize(SaveLessonRequest request)
    {
        var input = new SaveLessonRequest
        {
            GroupId = request.GroupId,
            SessionId = request.SessionId is > 0
                ? request.SessionId
                : null,
            Title = (request.Title ?? string.Empty).Trim(),
            Summary = NormalizeOptional(request.Summary),
            PriceEgp = request.PriceEgp is { } price
                ? Math.Round(price, 2, MidpointRounding.AwayFromZero)
                : null
        };

        Validator.ValidateObject(
            input,
            new ValidationContext(input),
            validateAllProperties: true);

        if (input.PriceEgp is { } set && set != 0 &&
            (set < LessonPricing.MinPriceEgp || set > LessonPricing.MaxPriceEgp))
        {
            throw new ValidationException(
                $"A paid lesson costs between {LessonPricing.MinPriceEgp:0} and " +
                $"{LessonPricing.MaxPriceEgp:#,0} EGP.");
        }

        return input;
    }

    // A linked session must belong to the same workspace and group.
    private static async Task ValidateSessionAsync(
        ApplicationDbContext context,
        int workspaceId,
        SaveLessonRequest input)
    {
        if (input.SessionId is not { } sessionId)
        {
            return;
        }

        var session = await context.ClassSessions
            .AsNoTracking()
            .Where(item =>
                item.Id == sessionId &&
                item.WorkspaceId == workspaceId)
            .Select(item => new { item.GroupId })
            .FirstOrDefaultAsync();

        if (session is null)
        {
            throw new ValidationException(
                "The selected session was not found.");
        }

        if (session.GroupId != input.GroupId)
        {
            throw new ValidationException(
                "The selected session belongs to a different group.");
        }
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? null
            : value.Trim();
    }
}
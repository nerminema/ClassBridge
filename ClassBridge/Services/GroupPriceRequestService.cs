using System.Globalization;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// An organization asks for a new fee and the group's teacher accepts or
// rejects it. Nothing else about the group changes, and what students have
// already paid for stays theirs.
public sealed class GroupPriceRequestService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    NotificationService notifications,
    AuthenticationStateProvider authentication,
    ILogger<GroupPriceRequestService> logger) : IGroupPriceRequestGateway
{
    private const string AlreadyWaiting = "There is already a request for this group waiting for the teacher.";

    public async Task RequestAsync(int groupId, NewPriceRequest request)
    {
        var user = await UserAsync();
        var note = Note(request.Note);

        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user, OrganizationPermission.Money);
        var group = await OrganizationAccess.RequireGroupAsync(db, scope, groupId);
        if (group.IsArchived) throw Error(409, "Restore this group first.");

        // The same limits as the teacher's own settings form.
        var fee = Math.Round(request.FeeEgp ?? 0m, 2, MidpointRounding.AwayFromZero);
        var min = group.BillingInterval == BillingInterval.PerLesson
            ? LessonPricing.MinPriceEgp
            : GroupPricing.MinFeeEgp;
        if (fee < min || fee > GroupPricing.MaxFeeEgp)
            throw Error(400, $"The fee must be between {min:0} and {GroupPricing.MaxFeeEgp:#,0} EGP.");
        if (fee == group.JoinFeeEgp) throw Error(400, "That is the price now.");

        if (await db.GroupPriceRequests.AnyAsync(r => r.GroupId == groupId &&
                                                      r.Status == PriceRequestStatus.Pending))
            throw Error(409, AlreadyWaiting);

        db.GroupPriceRequests.Add(new GroupPriceRequest
        {
            OrganizationId = scope.OrganizationId,
            GroupId = group.Id,
            TeacherUserId = group.OwnerUserId,
            BillingInterval = group.BillingInterval,
            OldFeeEgp = group.JoinFeeEgp,
            RequestedFeeEgp = fee,
            Note = note,
            RequestedByUserId = scope.UserId,
            CreatedAtUtc = DateTime.UtcNow
        });
        OrganizationAudit.Add(db, scope.OrganizationId, user, "price.request", "Group",
            group.Id.ToString(CultureInfo.InvariantCulture), group.Name,
            $"{Price(group.BillingInterval, group.JoinFeeEgp)} → {Price(group.BillingInterval, fee)}");

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Another manager asked first; one open request per group.
            throw Error(409, AlreadyWaiting);
        }

        await NotifyAsync(group.OwnerUserId, "Price change request",
            $"{scope.OrganizationName} asks you to change the price of {group.Name} to " +
            $"{Price(group.BillingInterval, fee)}.",
            $"/groups/{group.Id}/settings");
    }

    public async Task CancelAsync(int requestId)
    {
        var user = await UserAsync();
        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user, OrganizationPermission.Money);

        var request = await db.GroupPriceRequests.Include(r => r.Group)
            .FirstOrDefaultAsync(r => r.Id == requestId && r.OrganizationId == scope.OrganizationId)
            ?? throw Error(404, "That request was not found in your organization.");
        if (request.Status != PriceRequestStatus.Pending)
            throw Error(409, "This request was already answered or cancelled.");

        request.Status = PriceRequestStatus.Cancelled;
        request.AnsweredAtUtc = DateTime.UtcNow;
        OrganizationAudit.Add(db, scope.OrganizationId, user, "price.cancel", "Group",
            request.GroupId.ToString(CultureInfo.InvariantCulture), request.Group.Name);
        await SaveAnswerAsync(db);

        await NotifyAsync(request.TeacherUserId, "Price request withdrawn",
            $"{scope.OrganizationName} withdrew its price request for {request.Group.Name}.",
            $"/groups/{request.GroupId}/settings");
    }

    public async Task<PriceRequestItem?> GetForGroupAsync(int groupId)
    {
        var userId = UserId(await UserAsync());
        await using var db = await contextFactory.CreateDbContextAsync();

        var row = await Mine(db, userId)
            .Where(r => r.GroupId == groupId)
            .Select(r => new
            {
                Request = r,
                GroupName = r.Group.Name,
                OrganizationName = r.Organization.Name,
                RequestedBy = db.Users.Where(u => u.Id == r.RequestedByUserId)
                    .Select(u => u.FullName).FirstOrDefault()
            })
            .FirstOrDefaultAsync();

        if (row is null) return null;

        var item = row.Request;
        return new PriceRequestItem(item.Id, item.GroupId, row.GroupName, row.OrganizationName, "",
            row.RequestedBy ?? "", item.BillingInterval, item.OldFeeEgp, item.RequestedFeeEgp, item.Note,
            item.Status, Utc(item.CreatedAtUtc), null, null);
    }

    public async Task<List<int>> GetGroupsAwaitingMeAsync()
    {
        var userId = UserId(await UserAsync());
        await using var db = await contextFactory.CreateDbContextAsync();
        return await Mine(db, userId).Select(r => r.GroupId).ToListAsync();
    }

    public async Task AnswerAsync(int requestId, bool accept, string? note)
    {
        var user = await UserAsync();
        var userId = UserId(user);
        var answerNote = Note(note);

        await using var db = await contextFactory.CreateDbContextAsync();
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync()
            : null;

        var request = await db.GroupPriceRequests.Include(r => r.Group)
            .FirstOrDefaultAsync(r => r.Id == requestId && r.Group.OwnerUserId == userId)
            ?? throw Error(404, "That request was not found.");
        var group = request.Group;

        var open = await db.Workspaces.AsNoTracking()
            .AnyAsync(w => w.Id == group.WorkspaceId && w.IsActive &&
                           w.OrganizationId == request.OrganizationId &&
                           w.Organization!.IsActive);
        if (!open) throw Error(409, "This request can no longer be answered.");
        if (request.Status != PriceRequestStatus.Pending)
            throw Error(409, "This request was already answered or cancelled.");
        if (group.IsArchived) throw Error(409, "Restore this group before answering.");

        // The request was for the price as it was then.
        var outdated = accept && (group.BillingInterval != request.BillingInterval ||
                                  group.JoinFeeEgp != request.OldFeeEgp);

        request.Status = outdated ? PriceRequestStatus.Superseded
            : accept ? PriceRequestStatus.Accepted
            : PriceRequestStatus.Rejected;
        request.AnsweredAtUtc = DateTime.UtcNow;
        request.AnswerNote = outdated ? null : answerNote;

        if (accept && !outdated)
        {
            GroupService.ApplyFee(db, user, group, request.RequestedFeeEgp);
        }

        var organizationId = request.OrganizationId;
        var teacherName = user.Identity?.Name ?? "";
        if (!outdated)
        {
            OrganizationAudit.Add(db, organizationId, user, accept ? "price.accept" : "price.reject", "Group",
                group.Id.ToString(CultureInfo.InvariantCulture), group.Name, answerNote);
            teacherName = await db.Users.AsNoTracking()
                .Where(u => u.Id == userId).Select(u => u.FullName).FirstOrDefaultAsync() ?? teacherName;
        }

        await SaveAnswerAsync(db);
        if (transaction is not null) await transaction.CommitAsync();

        if (outdated)
            throw Error(409, "The price changed after this was asked, so the request was closed.");

        var owner = await db.Organizations.AsNoTracking()
            .Where(o => o.Id == organizationId).Select(o => o.OwnerUserId).FirstOrDefaultAsync();
        var verdict = accept ? "accepted" : "rejected";

        foreach (var recipient in new[] { request.RequestedByUserId, owner }
                     .Where(id => !string.IsNullOrWhiteSpace(id)).Distinct())
        {
            await NotifyAsync(recipient!, accept ? "Price request accepted" : "Price request rejected",
                $"{teacherName} {verdict} the new price for {group.Name}.", "/organization/groups");
        }
    }

    // ------------------------------------------------------------ plumbing

    // Open requests for groups the caller teaches now.
    private static IQueryable<GroupPriceRequest> Mine(ApplicationDbContext db, string userId) =>
        db.GroupPriceRequests.AsNoTracking()
            .Where(r => r.TeacherUserId == userId && r.Status == PriceRequestStatus.Pending &&
                        r.Group.OwnerUserId == userId && !r.Group.IsArchived &&
                        r.Group.Workspace.IsActive);

    // The row version refuses an answer to a request that changed meanwhile.
    private static async Task SaveAnswerAsync(ApplicationDbContext db)
    {
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw Error(409, "This request changed meanwhile. Reload and try again.");
        }
    }

    // A notice that fails does not undo the change.
    private async Task NotifyAsync(string userId, string title, string message, string link)
    {
        try
        {
            await notifications.CreateAsync(null, userId, NotificationType.Payment, title, message, link);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The price request notice could not be sent");
        }
    }

    private static string? Note(string? note)
    {
        var trimmed = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        return trimmed is { Length: > 500 }
            ? throw Error(400, "The note cannot exceed 500 characters.")
            : trimmed;
    }

    private static string UserId(ClaimsPrincipal user)
    {
        var id = user.FindFirstValue(ClaimTypes.NameIdentifier);
        return user.Identity?.IsAuthenticated == true && !string.IsNullOrWhiteSpace(id)
            ? id
            : throw Error(401, "Your session has expired. Please sign in again.");
    }

    private static string Price(BillingInterval interval, decimal fee) => BillingCycle.PriceText(interval, fee);

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private async Task<ClaimsPrincipal> UserAsync() =>
        (await authentication.GetAuthenticationStateAsync()).User;

    private static OrganizationOperationException Error(int status, string message) => new(status, message);
}

using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services.Ai;

// What happens when a student tries to use the assistant for something
// inappropriate: the first time only a warning to the student; from the second
// time a notice to the teachers and assistants of their groups as well. The
// notice names the kind of problem only, never the words. Warnings are counted with notification markers, so no table is needed.
public sealed class StudentConductService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    NotificationService notifications,
    ILogger<StudentConductService> logger)
{
    // Returns how many warnings the student now has from the assistant.
    public async Task<int> WarnAsync(string studentUserId, string kind)
    {
        await using var db = await contextFactory.CreateDbContextAsync();

        var name = await db.Users.AsNoTracking()
            .Where(u => u.Id == studentUserId)
            .Select(u => u.FullName)
            .FirstOrDefaultAsync();
        name = string.IsNullOrWhiteSpace(name) ? "A student" : name.Trim();

        var prefix = $"ai-warning:{studentUserId}:";
        var count = await db.NotificationMarkers.CountAsync(m => m.Key.StartsWith(prefix)) + 1;

        db.NotificationMarkers.Add(new NotificationMarker { Key = prefix + Guid.NewGuid().ToString("N") });
        await db.SaveChangesAsync();

        var memberships = await db.GroupMembers.AsNoTracking()
            .Where(m => m.UserId == studentUserId && m.Role == GroupRole.Student &&
                        m.Status == GroupMemberStatus.Active && !m.Group.IsArchived)
            .Select(m => new { m.GroupId, m.Group.WorkspaceId, m.Group.Name })
            .ToListAsync();

        var workspaceId = memberships.Select(m => (int?)m.WorkspaceId).FirstOrDefault();
        var groupIds = memberships.Select(m => m.GroupId).ToList();

        // The first time is only a warning to the student. From the second time on, the teachers are told.
        if (count <= 1)
        {
            await TrySendAsync(workspaceId, studentUserId, "Warning: inappropriate use of the assistant",
                $"The assistant cannot be used for {kind}. This is your warning. If it happens again, your teachers will be told.");
            return count;
        }

        await TrySendAsync(workspaceId, studentUserId, "Warning: inappropriate use of the assistant",
            $"The assistant cannot be used for {kind}. This is warning number {count} on your account, and your teachers have been told.");

        var staff = await db.GroupMembers.AsNoTracking()
            .Where(m => groupIds.Contains(m.GroupId) && m.Status == GroupMemberStatus.Active &&
                        (m.Role == GroupRole.Teacher || m.Role == GroupRole.Assistant))
            .Select(m => m.UserId)
            .ToListAsync();

        var owners = await db.Workspaces.AsNoTracking()
            .Where(w => memberships.Select(x => x.WorkspaceId).Contains(w.Id))
            .Select(w => w.OwnerUserId)
            .ToListAsync();

        var groupNames = string.Join(", ", memberships.Select(m => m.Name).Distinct());

        foreach (var recipient in staff.Concat(owners).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct())
        {
            await TrySendAsync(workspaceId, recipient!, $"{name} was warned by the AI assistant",
                $"{name}{(groupNames.Length > 0 ? $" ({groupNames})" : "")} tried to use the AI assistant for {kind}. " +
                $"The message was blocked and they received warning number {count}.");
        }

        return count;
    }

    private async Task TrySendAsync(int? workspaceId, string userId, string title, string message)
    {
        try
        {
            await notifications.CreateAsync(workspaceId, userId, NotificationType.StudentAlert, title, message, null);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not send an assistant warning notification");
        }
    }
}

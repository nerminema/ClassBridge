using System.Security.Claims;
using ClassBridge.Data;
using ClassBridge.Models;

namespace ClassBridge.Services;

// Records sensitive changes made inside a workspace (SCR-76). The entry is
// added to the caller's context, so it is saved together with the change
// it describes: either both are stored or neither is.
public static class WorkspaceAudit
{
    public static void Add(
        ApplicationDbContext context,
        int workspaceId,
        ClaimsPrincipal user,
        string action,
        string targetType,
        string? targetId,
        string? targetName,
        string? details = null)
    {
        context.WorkspaceAuditEntries.Add(new WorkspaceAuditEntry
        {
            WorkspaceId = workspaceId,
            ActorUserId = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown",
            Action = Truncate(action, 60)!,
            TargetType = Truncate(targetType, 30)!,
            TargetId = Truncate(targetId, 450),
            TargetName = Truncate(targetName, 200),
            Details = Truncate(details, 500),
            CreatedAtUtc = DateTime.UtcNow
        });
    }

    private static string? Truncate(string? value, int max) =>
        value is null || value.Length <= max ? value : value[..(max - 1)] + "…";
}

using System.Security.Claims;
using ClassBridge.Data;
using ClassBridge.Models;

namespace ClassBridge.Services;

// One line per change an organization's owner or managers make; saved with
// the change itself.
public static class OrganizationAudit
{
    public static void Add(
        ApplicationDbContext context,
        int organizationId,
        ClaimsPrincipal user,
        string action,
        string targetType,
        string? targetId,
        string? targetName,
        string? details = null)
    {
        context.OrganizationAuditEntries.Add(new OrganizationAuditEntry
        {
            OrganizationId = organizationId,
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

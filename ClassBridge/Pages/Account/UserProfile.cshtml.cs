using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Pages.Account;

[Authorize]
public class UserProfileModel : PageModel
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ApplicationDbContext _context;

    public UserProfileModel(
        UserManager<ApplicationUser> userManager,
        ApplicationDbContext context)
    {
        _userManager = userManager;
        _context = context;
    }

    public sealed record LinkedPerson(string Id, string Name);

    public string FullName { get; private set; } = string.Empty;
    public string AccountType { get; private set; } = string.Empty;
    public string Initial { get; private set; } = "?";
    public string? PictureFileName { get; private set; }
    public bool IsSelf { get; private set; }

    public string? ParentId { get; private set; }
    public string? ParentName { get; private set; }

    public List<LinkedPerson> Students { get; } = new();

    public async Task<IActionResult> OnGetAsync(string id)
    {
        var viewer = await _userManager.GetUserAsync(User);

        if (viewer is null)
        {
            return Challenge();
        }

        var target = await _userManager.FindByIdAsync(id);

        if (target is null)
        {
            return NotFound();
        }

        if (!await CanViewAsync(viewer, target))
        {
            return Forbid();
        }

        IsSelf = viewer.Id == target.Id;
        FullName = string.IsNullOrWhiteSpace(target.FullName) ? "User" : target.FullName;
        PictureFileName = target.ProfilePictureFileName;

        Initial = string.IsNullOrWhiteSpace(target.FullName)
            ? "?"
            : target.FullName.Trim()[..1].ToUpperInvariant();

        var roles = await _userManager.GetRolesAsync(target);
        AccountType = string.Join(", ", roles.Select(r =>
            r == AppRoles.OrganizationManager ? "Organization manager" : r));

        // Parent line for a student with a confirmed link.
        if (target.ParentLinkStatus == ParentLinks.Confirmed
            && target.ParentUserId is not null)
        {
            var parent = await _userManager.FindByIdAsync(target.ParentUserId);

            if (parent is not null)
            {
                ParentId = parent.Id;
                ParentName = string.IsNullOrWhiteSpace(parent.FullName)
                    ? "Parent"
                    : parent.FullName;
            }
        }

        // Students linked to this account, limited to the ones the viewer may see.
        var children = await _userManager.Users
            .Where(u => u.ParentUserId == target.Id
                     && u.ParentLinkStatus == ParentLinks.Confirmed)
            .OrderBy(u => u.FullName)
            .ToListAsync();

        foreach (var child in children)
        {
            if (await CanViewAsync(viewer, child))
            {
                Students.Add(new LinkedPerson(
                    child.Id,
                    string.IsNullOrWhiteSpace(child.FullName) ? "Student" : child.FullName));
            }
        }

        return Page();
    }

    private async Task<bool> CanViewAsync(ApplicationUser viewer, ApplicationUser target)
    {
        // Your own page.
        if (viewer.Id == target.Id)
        {
            return true;
        }

        // The viewer is the confirmed parent of the target.
        if (target.ParentLinkStatus == ParentLinks.Confirmed
            && target.ParentUserId == viewer.Id)
        {
            return true;
        }

        // The target is the viewer's own confirmed parent.
        if (viewer.ParentLinkStatus == ParentLinks.Confirmed
            && viewer.ParentUserId == target.Id)
        {
            return true;
        }

        // An organization's owner and People managers see its members.
        if (User.IsInRole(AppRoles.Organization) || User.IsInRole(AppRoles.OrganizationManager))
        {
            return await ManagesAsync(target.Id);
        }

        // Teachers and assistants can see people in their own workspaces.
        var roles = await _userManager.GetRolesAsync(viewer);
        var isStaff = roles.Contains(AppRoles.Teacher)
                   || roles.Contains(AppRoles.Assistant);

        if (!isStaff)
        {
            return false;
        }

        if (await SharesWorkspaceAsync(viewer.Id, target.Id))
        {
            return true;
        }

        // ...and the confirmed parents of those people.
        var childIds = await _userManager.Users
            .Where(u => u.ParentUserId == target.Id
                     && u.ParentLinkStatus == ParentLinks.Confirmed)
            .Select(u => u.Id)
            .ToListAsync();

        foreach (var childId in childIds)
        {
            if (await SharesWorkspaceAsync(viewer.Id, childId))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<bool> ManagesAsync(string memberUserId)
    {
        try
        {
            var scope = await OrganizationAccess.ResolveAsync(_context, User, OrganizationPermission.People);
            return await _context.OrganizationMembers.AnyAsync(m =>
                m.OrganizationId == scope.OrganizationId && m.UserId == memberUserId);
        }
        catch (OrganizationOperationException)
        {
            return false;
        }
    }

    private Task<bool> SharesWorkspaceAsync(string firstUserId, string secondUserId) =>
        _context.WorkspaceMembers
            .Where(a => a.UserId == firstUserId && a.IsActive)
            .AnyAsync(a => _context.WorkspaceMembers.Any(b =>
                b.WorkspaceId == a.WorkspaceId
                && b.UserId == secondUserId
                && b.IsActive));
}
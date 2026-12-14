using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Security.Cryptography;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public sealed class ServerStaffAccountGateway(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    IServiceScopeFactory scopes,
    GroupService groups,
    AuthenticationStateProvider authentication) : IStaffAccountGateway
{
    public async Task<CreatedStaffAccount> CreateAsync(CreateStaffAccountRequest request)
    {
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null || !user.IsInRole(AppRoles.Teacher)) throw Error(403, "Only a teacher can create staff accounts.");

        request.FullName = (request.FullName ?? "").Trim();
        request.Email = (request.Email ?? "").Trim();
        var problems = new List<ValidationResult>();
        if (!Validator.TryValidateObject(request, new ValidationContext(request), problems, validateAllProperties: true))
            throw Error(400, string.Join(" ", problems.Select(p => p.ErrorMessage)));

        await using var db = await contextFactory.CreateDbContextAsync();
        var workspaceId = await db.Workspaces
            .Where(w => w.IsActive && w.OwnerUserId == userId)
            .OrderBy(w => w.Id)
            .Select(w => (int?)w.Id)
            .FirstOrDefaultAsync() ?? throw Error(403, "An active teacher workspace is required.");

        // Check the groups before an account exists.
        var open = await db.Groups
            .Where(g => g.WorkspaceId == workspaceId && !g.IsArchived)
            .Select(g => g.Id)
            .ToListAsync();
        var chosen = request.AllGroups ? open : open.Where(request.GroupIds.Contains).ToList();
        if (!request.AllGroups && chosen.Count == 0)
            throw Error(400, "Choose at least one group, or the whole workspace.");

        var password = string.IsNullOrEmpty(request.Password) ? NewPassword() : request.Password;

        // A fresh scope, so a long-lived page never reuses a tracked account.
        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        if (await users.FindByEmailAsync(request.Email) is not null)
            throw Error(409, "An account already uses this email address. Use the assign form to add an existing assistant.");

        var account = new ApplicationUser
        {
            UserName = request.Email,
            Email = request.Email,
            FullName = request.FullName,
            RequestedRole = AppRoles.Assistant,
            RegistrationStatus = 1,
            CreatedAtUtc = DateTime.UtcNow
        };
        Require(await users.CreateAsync(account, password));

        try
        {
            Require(await users.AddToRoleAsync(account, AppRoles.Assistant));
            var claims = new List<Claim> { new(StaffClaims.TempPassword, "1") };
            if (request.AllGroups) claims.Add(new Claim(StaffClaims.AllGroups, workspaceId.ToString()));
            Require(await users.AddClaimsAsync(account, claims));

            foreach (var groupId in chosen)
            {
                await groups.AddMemberAsync(user, groupId, new AddGroupMemberRequest
                {
                    UserId = account.Id,
                    Role = GroupRole.Assistant
                });
            }
        }
        catch (Exception)
        {
            // All or nothing: a half set-up account would block this email.
            await db.GroupMembers.Where(m => m.UserId == account.Id).ExecuteDeleteAsync();
            await users.DeleteAsync(account);
            throw;
        }

        WorkspaceAudit.Add(db, workspaceId, user, "staff.create", "User", account.Id, account.FullName,
            request.AllGroups ? "Whole workspace" : $"{chosen.Count} group(s)");
        await db.SaveChangesAsync();
        return new CreatedStaffAccount(account.FullName, request.Email, password);
    }

    private static void Require(IdentityResult result)
    {
        if (!result.Succeeded) throw Error(400, string.Join(" ", result.Errors.Select(e => e.Description)));
    }

    // Meets the password rules; read out loud or typed once.
    private static string NewPassword()
    {
        const string letters = "abcdefghjkmnpqrstuvwxyz23456789";
        var random = new string(Enumerable.Range(0, 8)
            .Select(_ => letters[RandomNumberGenerator.GetInt32(letters.Length)]).ToArray());
        return $"Cb-{random}{RandomNumberGenerator.GetInt32(10)}";
    }

    private static WorkspaceOperationException Error(int status, string message) => new(status, message);
}

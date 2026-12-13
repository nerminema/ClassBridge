using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

// Server rendering calls the service directly with the signed-in user.
public sealed class ServerWorkspaceGateway(
    WorkspaceService workspace, AuthenticationStateProvider authentication) : IWorkspaceGateway
{
    private async Task<ClaimsPrincipal> U() => (await authentication.GetAuthenticationStateAsync()).User;

    public async Task<List<AssistantAccess>> GetPermissionsAsync() =>
        await workspace.GetPermissionsAsync(await U());

    public async Task SavePermissionsAsync(ChangeAssistantAccess change) =>
        await workspace.SavePermissionsAsync(await U(), change);

    public async Task<WorkspaceProfile> GetProfileAsync() =>
        await workspace.GetProfileAsync(await U());

    public async Task<WorkspaceProfile> SaveProfileAsync(WorkspaceProfile profile) =>
        await workspace.SaveProfileAsync(await U(), profile);

    public async Task<List<SubjectItem>> GetSubjectsAsync(bool includeArchived) =>
        await workspace.GetSubjectsAsync(await U(), includeArchived);

    public async Task<SubjectItem> SaveSubjectAsync(int? id, SaveSubjectRequest request) =>
        await workspace.SaveSubjectAsync(await U(), id, request);

    public async Task SetSubjectArchivedAsync(int id, bool archived) =>
        await workspace.SetSubjectArchivedAsync(await U(), id, archived);

    public async Task<List<TermItem>> GetTermsAsync(bool includeArchived) =>
        await workspace.GetTermsAsync(await U(), includeArchived);

    public async Task<TermItem> SaveTermAsync(int? id, SaveTermRequest request) =>
        await workspace.SaveTermAsync(await U(), id, request);

    public async Task SetTermArchivedAsync(int id, bool archived) =>
        await workspace.SetTermArchivedAsync(await U(), id, archived);

    public async Task<List<StaffMemberItem>> GetStaffAsync() =>
        await workspace.GetStaffAsync(await U());

    public async Task AssignStaffAsync(AssignStaffRequest request) =>
        await workspace.AssignStaffAsync(await U(), request);

    public async Task UnassignStaffAsync(string userId, int groupId) =>
        await workspace.UnassignStaffAsync(await U(), groupId, userId);

    public async Task<GroupFormOptions> GetGroupFormOptionsAsync() =>
        await workspace.GetGroupFormOptionsAsync(await U());

    public async Task<WorkspaceAuditListResponse> GetAuditAsync(string? search, string? type, int page) =>
        await workspace.GetAuditAsync(await U(), search, type, page);

    public async Task<ArchivedRecordsResponse> GetArchivedAsync(string? search, string? type, int page) =>
        await workspace.GetArchivedAsync(await U(), search, type, page);

    public async Task RestoreAsync(string type, int id) =>
        await workspace.RestoreAsync(await U(), type, id);
}

using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

// Teacher-only workspace screens. Errors arrive as WorkspaceOperationException.
public interface IWorkspaceGateway
{
    Task<List<AssistantAccess>> GetPermissionsAsync();
    Task SavePermissionsAsync(ChangeAssistantAccess change);

    Task<WorkspaceProfile> GetProfileAsync();
    Task<WorkspaceProfile> SaveProfileAsync(WorkspaceProfile profile);

    Task<List<SubjectItem>> GetSubjectsAsync(bool includeArchived);
    Task<SubjectItem> SaveSubjectAsync(int? id, SaveSubjectRequest request);
    Task SetSubjectArchivedAsync(int id, bool archived);

    Task<List<TermItem>> GetTermsAsync(bool includeArchived);
    Task<TermItem> SaveTermAsync(int? id, SaveTermRequest request);
    Task SetTermArchivedAsync(int id, bool archived);

    Task<List<StaffMemberItem>> GetStaffAsync();
    Task AssignStaffAsync(AssignStaffRequest request);
    Task UnassignStaffAsync(string userId, int groupId);

    Task<GroupFormOptions> GetGroupFormOptionsAsync();

    Task<WorkspaceAuditListResponse> GetAuditAsync(string? search, string? type, int page);

    Task<ArchivedRecordsResponse> GetArchivedAsync(string? search, string? type, int page);
    Task RestoreAsync(string type, int id);
}

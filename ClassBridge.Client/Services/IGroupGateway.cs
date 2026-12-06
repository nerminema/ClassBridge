using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IGroupGateway
{
    Task<List<GroupCard>> GetMyGroupsAsync();

    // Active groups of the teacher's workspace, for the group pickers.
    Task<List<GroupOption>> GetOptionsAsync();

    Task<GroupDetails> CreateGroupAsync(SaveGroupRequest request);

    // Null when the group does not exist or the viewer is not a member.
    Task<GroupDetails?> GetGroupAsync(int id);

    Task<GroupDetails> UpdateGroupAsync(int id, SaveGroupRequest request);

    Task<GroupDetails> SetArchivedAsync(int id, bool archived);

    Task<List<GroupMemberItem>> GetMembersAsync(
        int groupId,
        string? filter,
        string? search);

    Task<List<GroupCandidate>> GetCandidatesAsync(int groupId);

    Task AddMemberAsync(int groupId, AddGroupMemberRequest request);

    Task ApplyActionAsync(
        int groupId,
        string userId,
        GroupMemberAction action);

    Task<ClassroomResponse?> GetClassroomAsync(int groupId);
}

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

    // A new group with copies of this group's lessons and files.
    Task<GroupDetails> CopyGroupAsync(int id, CopyGroupRequest request);

    Task<List<GroupMemberItem>> GetMembersAsync(
        int groupId,
        string? filter,
        string? search);

    Task<List<GroupCandidate>> GetCandidatesAsync(int groupId);

    Task AddMemberAsync(int groupId, AddGroupMemberRequest request);

    Task RecordCashAsync(int groupId, string studentUserId, decimal amountEgp);

    Task RemoveCashAsync(int groupId, string studentUserId);

    Task ApplyActionAsync(
        int groupId,
        string userId,
        GroupMemberAction action);

    Task<ClassroomResponse?> GetClassroomAsync(int groupId);

    // The group link. Null when the link is not valid.
    Task<GroupJoinInfo?> GetJoinInfoAsync(string token);

    // Pays the fee and joins (or renews through the link).
    Task<GroupJoinResult> JoinAsync(string token);

    // A member renews from inside the group.
    Task<GroupJoinResult> RenewAsync(int groupId);

    // A student buys one paid lesson.
    Task<LessonPurchaseResult> BuyLessonAsync(int lessonId);

    // Owner only: the old link stops working.
    Task<GroupDetails> RegenerateJoinLinkAsync(int groupId);

    // Owner only.
    Task<GroupEarnings> GetEarningsAsync(int groupId);

    // Other open groups (same workspace) where the viewer is staff.
    Task<List<GroupOption>> GetTransferTargetsAsync(int groupId);

    // Staff of both groups: moves a student, keeping their paid period.
    Task TransferStudentAsync(
        int groupId,
        string studentUserId,
        TransferMemberRequest request);

    // Teacher or assistant of the group: students see the graded results.
    Task<PublishQuizResultsResult> PublishQuizResultsAsync(
        int groupId,
        int quizId);
}

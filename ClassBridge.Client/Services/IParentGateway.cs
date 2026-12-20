using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

// A monthly report a teacher published to this parent.
public sealed record FamilyReport(int Id, int ProfileId, DateOnly Month, string School, DateTime PublishedUtc, string ZoneId, DateOnly? End = null)
{
    // "December 2026", "3 Dec 2026" or "1 Dec – 7 Dec 2026".
    public string Period => ReportPeriod.Label(Month, End);
}

// A student who asked to be linked to this parent and is waiting for an answer.
public sealed record FamilyLinkRequest(string StudentUserId, string Name, DateTime RequestedUtc);

public interface IParentGateway
{
    Task<List<FamilyChild>> GetFamilyAsync();
    Task<List<FamilyLinkRequest>> GetLinkRequestsAsync();
    // False when that request is no longer waiting.
    Task<bool> AnswerLinkRequestAsync(string studentUserId, bool accept);
    Task<List<FamilyReport>> GetPublishedReportsAsync();

    // Parent only: pay for a confirmed child (profileId from GetFamilyAsync).
    Task<FamilyPaymentResult> PayChildGroupAsync(int profileId, int groupId);
    Task<FamilyPaymentResult> PayChildLessonAsync(int profileId, int lessonId);

    Task<ParentListResponse> GetParentsAsync(string? search, int page = 1);
    Task<ParentDetailsResponse> GetParentAsync(string userId);
    Task<CreateParentResponse> CreateParentAsync(CreateParentRequest request);
    Task<ParentDetailsResponse> UpdateParentAsync(string userId, SaveParentRequest request);
    Task<ResendInvitationResponse> ResendInvitationAsync(string userId);

    Task<ParentLinkListResponse> GetLinksAsync(string? filter);
    Task<ParentLinkOptionsResponse> GetLinkOptionsAsync();
    Task CreateLinkAsync(CreateParentLinkRequest request);
    Task ApproveLinkAsync(int studentId);
    Task RevokeLinkAsync(int studentId);
}

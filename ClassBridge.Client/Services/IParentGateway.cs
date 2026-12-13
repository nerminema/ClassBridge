using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IParentGateway
{
    Task<List<FamilyChild>> GetFamilyAsync();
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

using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

// Server rendering calls the service directly with the signed-in user.
public sealed class ServerParentGateway(
    ParentService parents,
    StudentProgressService progress,
    FamilyPaymentService payments,
    WorkspaceService workspace,
    ParentLinkRequestService linkRequests,
    AuthenticationStateProvider authentication,
    NavigationManager navigation) : IParentGateway
{
    private async Task<ClaimsPrincipal> UserAsync() =>
        (await authentication.GetAuthenticationStateAsync()).User;

    public async Task<List<FamilyChild>> GetFamilyAsync() =>
        await progress.GetFamilyAsync(await UserAsync());

    public async Task<List<FamilyLinkRequest>> GetLinkRequestsAsync() =>
        await linkRequests.GetRequestsAsync(await UserAsync());

    public async Task<bool> AnswerLinkRequestAsync(string studentUserId, bool accept) =>
        await linkRequests.AnswerAsync(await UserAsync(), studentUserId, accept);

    public async Task<List<FamilyReport>> GetPublishedReportsAsync() =>
        (await workspace.ParentPublicationsAsync(await UserAsync(), null))
            .Select(p => new FamilyReport(p.Id, p.Report.Student.Id, p.Report.Month, p.Report.School, p.PublishedUtc, p.Report.Zone, p.Report.End))
            .ToList();

    public async Task<FamilyPaymentResult> PayChildGroupAsync(int profileId, int groupId) =>
        await payments.PayGroupAsync(await UserAsync(), profileId, groupId);

    public async Task<FamilyPaymentResult> PayChildLessonAsync(int profileId, int lessonId) =>
        await payments.PayLessonAsync(await UserAsync(), profileId, lessonId);

    public async Task<ParentListResponse> GetParentsAsync(string? search, int page = 1) =>
        await parents.GetParentsAsync(await UserAsync(), search, page);

    public async Task<ParentDetailsResponse> GetParentAsync(string userId) =>
        await parents.GetParentAsync(await UserAsync(), userId);

    public async Task<CreateParentResponse> CreateParentAsync(CreateParentRequest request) =>
        await parents.CreateParentAsync(await UserAsync(), request, navigation.BaseUri);

    public async Task<ParentDetailsResponse> UpdateParentAsync(string userId, SaveParentRequest request) =>
        await parents.UpdateParentAsync(await UserAsync(), userId, request);

    public async Task<ResendInvitationResponse> ResendInvitationAsync(string userId) =>
        await parents.ResendInvitationAsync(await UserAsync(), userId, navigation.BaseUri);

    public async Task<ParentLinkListResponse> GetLinksAsync(string? filter) =>
        await parents.GetLinksAsync(await UserAsync(), filter);

    public async Task<ParentLinkOptionsResponse> GetLinkOptionsAsync() =>
        await parents.GetLinkOptionsAsync(await UserAsync());

    public async Task CreateLinkAsync(CreateParentLinkRequest request) =>
        await parents.CreateLinkAsync(await UserAsync(), request);

    public async Task ApproveLinkAsync(int studentId) =>
        await parents.ApproveLinkAsync(await UserAsync(), studentId);

    public async Task RevokeLinkAsync(int studentId) =>
        await parents.RevokeLinkAsync(await UserAsync(), studentId);
}

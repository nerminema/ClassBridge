using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

// Server rendering uses the authenticated principal directly. It does not make
// a loopback HTTP request that would lose the browser's authentication cookie.
public sealed class ServerStudentGateway(
    StudentService students, AuthenticationStateProvider authentication) : IStudentGateway
{
    public async Task<StudentListResponse> GetStudentsAsync(string? search, int page = 1,
        bool includeArchived = false, int? groupId = null) => await students.GetStudentsAsync(
            (await authentication.GetAuthenticationStateAsync()).User, search, page, includeArchived, groupId);

    public async Task<StudentDetailsResponse> GetStudentAsync(int id) =>
        await students.GetStudentAsync((await authentication.GetAuthenticationStateAsync()).User, id);

    public async Task<StudentHistoryResponse> GetHistoryAsync(int id) =>
        await students.GetHistoryAsync((await authentication.GetAuthenticationStateAsync()).User, id);

    public async Task<StudentDetailsResponse> CreateStudentAsync(CreateStudentRequest request) =>
        await students.CreateStudentAsync((await authentication.GetAuthenticationStateAsync()).User, request);

    public async Task<StudentDetailsResponse> UpdateStudentAsync(int id, UpdateStudentRequest request) =>
        await students.UpdateStudentAsync((await authentication.GetAuthenticationStateAsync()).User, id, request);

    public async Task<StudentDetailsResponse> ArchiveStudentAsync(int id, ChangeStudentStatusRequest request) =>
        await students.SetArchivedAsync((await authentication.GetAuthenticationStateAsync()).User, id, true, request);

    public async Task<StudentDetailsResponse> RestoreStudentAsync(int id, ChangeStudentStatusRequest request) =>
        await students.SetArchivedAsync((await authentication.GetAuthenticationStateAsync()).User, id, false, request);

    public async Task<StudentDetailsResponse> RemoveFlagAsync(int id) =>
        await students.RemoveFlagAsync((await authentication.GetAuthenticationStateAsync()).User, id);
}

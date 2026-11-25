using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerStudentGateway : IStudentGateway
{
    private readonly StudentService _studentService;
    private readonly AuthenticationStateProvider _authenticationState;

    public ServerStudentGateway(
        StudentService studentService,
        AuthenticationStateProvider authenticationState)
    {
        _studentService = studentService;
        _authenticationState = authenticationState;
    }

    public async Task<StudentListResponse> GetStudentsAsync(
        string? search,
        int page = 1)
    {
        var state =
            await _authenticationState.GetAuthenticationStateAsync();

        return await _studentService.GetStudentsAsync(
            state.User,
            search,
            page);
    }
}
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

// Calls the service directly with the signed-in user.
public sealed class ServerLessonAttendanceGateway(
    LessonAttendanceService attendance,
    AuthenticationStateProvider authenticationState) : ILessonAttendanceGateway
{
    public async Task<LessonAttendanceSheet?> GetSheetAsync(int lessonId, string baseUri) =>
        await attendance.GetSheetAsync(await GetUserAsync(), lessonId, baseUri);

    public async Task<LessonWatchState?> GetWatchAsync(int lessonId, string baseUri) =>
        await attendance.GetWatchAsync(await GetUserAsync(), lessonId, baseUri);

    public async Task<LessonWatchState?> ReportWatchingAsync(int lessonId, bool watched, string baseUri) =>
        await attendance.ReportWatchingAsync(await GetUserAsync(), lessonId, watched, baseUri);

    public async Task<LessonWatchState?> MarkWatchedAsync(int lessonId, string baseUri) =>
        await attendance.MarkWatchedAsync(await GetUserAsync(), lessonId, baseUri);

    private async Task<ClaimsPrincipal> GetUserAsync() =>
        (await authenticationState.GetAuthenticationStateAsync()).User;
}

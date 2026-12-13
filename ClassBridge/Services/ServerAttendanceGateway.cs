using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public class ServerAttendanceGateway : IAttendanceGateway
{
    private readonly AuthenticationStateProvider _authentication;
    private readonly AttendanceService _attendance;

    public ServerAttendanceGateway(
        AuthenticationStateProvider authentication,
        AttendanceService attendance)
    {
        _authentication = authentication;
        _attendance = attendance;
    }

    private async Task<System.Security.Claims.ClaimsPrincipal> UserAsync() =>
        (await _authentication.GetAuthenticationStateAsync()).User;

    public async Task<AttendanceClock> GetClockAsync() => await _attendance.GetClockAsync(await UserAsync());

    public async Task<List<GroupOption>> GetGroupsAsync(CancellationToken cancellationToken = default) =>
        await _attendance.GetGroupsAsync(await UserAsync(), cancellationToken);

    public async Task<List<AttendanceSessionItem>> GetSessionsAsync(
        DateTime? fromUtc, DateTime? toUtc, int? groupId,
        CancellationToken cancellationToken = default) =>
        await _attendance.GetSessionsAsync(
            await UserAsync(), fromUtc, toUtc, groupId, cancellationToken);

    public async Task<AttendanceRegister> GetRegisterAsync(
        int sessionId, CancellationToken cancellationToken = default) =>
        await _attendance.GetRegisterAsync(await UserAsync(), sessionId, cancellationToken)
            ?? throw new KeyNotFoundException();

    public async Task<AttendanceRegister> SaveRegisterAsync(
        int sessionId, SaveAttendanceRequest request,
        CancellationToken cancellationToken = default) =>
        await _attendance.SaveRegisterAsync(await UserAsync(), sessionId, request, cancellationToken)
            ?? throw new KeyNotFoundException();

    public async Task<AttendanceHistoryResponse> GetHistoryAsync(
        int? groupId, int? studentId, DateTime? fromUtc, DateTime? toUtc, int page,
        CancellationToken cancellationToken = default) =>
        await _attendance.GetHistoryAsync(
            await UserAsync(), groupId, studentId, fromUtc, toUtc, page, cancellationToken);

    public async Task<AttendanceHistoryItem> CorrectAsync(
        int recordId, CorrectAttendanceRequest request,
        CancellationToken cancellationToken = default) =>
        await _attendance.CorrectAsync(await UserAsync(), recordId, request, cancellationToken)
            ?? throw new KeyNotFoundException();

    public async Task<List<AttendanceChangeItem>> GetChangesAsync(
        int recordId, CancellationToken cancellationToken = default) =>
        await _attendance.GetChangesAsync(await UserAsync(), recordId, cancellationToken)
            ?? throw new KeyNotFoundException();

    public async Task<AttendanceSummaryResponse> GetSummaryAsync(
        int? groupId, DateTime? fromUtc, DateTime? toUtc,
        CancellationToken cancellationToken = default) =>
        await _attendance.GetSummaryAsync(
            await UserAsync(), groupId, fromUtc, toUtc, cancellationToken);
}
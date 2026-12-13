using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IAttendanceGateway
{
    Task<AttendanceClock> GetClockAsync();

    Task<List<GroupOption>> GetGroupsAsync(CancellationToken cancellationToken = default);

    Task<List<AttendanceSessionItem>> GetSessionsAsync(
        DateTime? fromUtc, DateTime? toUtc, int? groupId,
        CancellationToken cancellationToken = default);

    Task<AttendanceRegister> GetRegisterAsync(
        int sessionId, CancellationToken cancellationToken = default);

    Task<AttendanceRegister> SaveRegisterAsync(
        int sessionId, SaveAttendanceRequest request,
        CancellationToken cancellationToken = default);

    Task<AttendanceHistoryResponse> GetHistoryAsync(
        int? groupId, int? studentId, DateTime? fromUtc, DateTime? toUtc, int page,
        CancellationToken cancellationToken = default);

    Task<AttendanceHistoryItem> CorrectAsync(
        int recordId, CorrectAttendanceRequest request,
        CancellationToken cancellationToken = default);

    Task<List<AttendanceChangeItem>> GetChangesAsync(
        int recordId, CancellationToken cancellationToken = default);

    Task<AttendanceSummaryResponse> GetSummaryAsync(
        int? groupId, DateTime? fromUtc, DateTime? toUtc,
        CancellationToken cancellationToken = default);
}
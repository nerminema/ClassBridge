using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IStudentGateway
{
    Task<StudentListResponse> GetStudentsAsync(string? search, int page = 1,
        bool includeArchived = false, int? groupId = null);
    Task<StudentDetailsResponse> GetStudentAsync(int id);
    Task<StudentHistoryResponse> GetHistoryAsync(int id);
    Task<StudentDetailsResponse> CreateStudentAsync(CreateStudentRequest request);
    Task<StudentDetailsResponse> UpdateStudentAsync(int id, UpdateStudentRequest request);
    Task<StudentDetailsResponse> ArchiveStudentAsync(int id, ChangeStudentStatusRequest request);
    Task<StudentDetailsResponse> RestoreStudentAsync(int id, ChangeStudentStatusRequest request);
    Task<StudentDetailsResponse> RemoveFlagAsync(int id);
}

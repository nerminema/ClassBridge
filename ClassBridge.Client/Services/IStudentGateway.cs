using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IStudentGateway
{
    Task<StudentListResponse> GetStudentsAsync(
        string? search,
        int page = 1);
}
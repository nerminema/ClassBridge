using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IAssignmentGateway
{
    Task<AssignmentListResponse> GetAssignmentsAsync(
        string? search,
        int page = 1);

    Task<AssignmentDetails?> GetAssignmentAsync(int id);

    Task<AssignmentDetails> CreateAssignmentAsync(
        SaveAssignmentRequest request);

    Task<AssignmentDetails?> UpdateAssignmentAsync(
        int id,
        SaveAssignmentRequest request);
}
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IAssignmentGateway
{
    Task<AssignmentListResponse> GetAssignmentsAsync(
        string? search,
        int page = 1,
        int? groupId = null);

    Task<AssignmentDetails?> GetAssignmentAsync(int id);

    Task<AssignmentDetails> CreateAssignmentAsync(
        SaveAssignmentRequest request);

    Task<AssignmentDetails?> UpdateAssignmentAsync(
        int id,
        SaveAssignmentRequest request);

    Task<List<AssignmentMaterialItem>> GetAssignmentMaterialsAsync(int assignmentId);

    Task<AssignmentMaterialItem> UploadAssignmentMaterialAsync(
        int assignmentId,
        string? title,
        string fileName,
        Stream content);

    Task DeleteAssignmentMaterialAsync(int id);
}
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface ISubmissionGateway
{
    Task<AssignmentSubmissionsResponse?> GetSubmissionsAsync(
        int assignmentId);

    Task<SubmissionDetails?> GetSubmissionAsync(
        int assignmentId,
        int studentId);

    Task<SubmissionDetails?> GradeSubmissionAsync(
        int assignmentId,
        int studentId,
        GradeSubmissionRequest request);
}
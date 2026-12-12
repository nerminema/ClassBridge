using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IAttemptReviewGateway
{
    Task<AttemptReviewDetails?> GetAsync(int attemptId);

    Task<AttemptReviewDetails?> SaveAsync(int attemptId, SaveMarksRequest request);
}
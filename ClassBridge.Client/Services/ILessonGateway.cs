using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface ILessonGateway
{
    Task<LessonListResponse> GetLessonsAsync(
        string? search,
        int? groupId,
        int page = 1);

    Task<LessonListItem?> GetLessonAsync(int id);

    Task<LessonListItem> CreateLessonAsync(SaveLessonRequest request);

    Task<LessonListItem> UpdateLessonAsync(
        int id,
        SaveLessonRequest request);
}
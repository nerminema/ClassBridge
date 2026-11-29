using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IAnnouncementGateway
{
    Task<AnnouncementListResponse> GetAnnouncementsAsync(
        string? search,
        int? groupId,
        AnnouncementStatusFilter status,
        int page = 1);

    Task<AnnouncementItem?> GetAnnouncementAsync(int id);

    Task<AnnouncementItem> CreateAnnouncementAsync(
        SaveAnnouncementRequest request);

    Task<AnnouncementItem> UpdateAnnouncementAsync(
        int id,
        SaveAnnouncementRequest request);

    Task<AnnouncementItem> SetPublishedAsync(int id, bool isPublished);

    Task DeleteAnnouncementAsync(int id);
}
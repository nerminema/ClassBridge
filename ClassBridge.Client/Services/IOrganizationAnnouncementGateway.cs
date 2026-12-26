using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IOrganizationAnnouncementGateway
{
    // The owner and managers with the announcements permission.
    Task<OrganizationNoticeBoard> GetBoardAsync();

    Task PublishAsync(NewOrganizationNotice request);

    Task SetArchivedAsync(int id, bool archived);

    // What is addressed to the signed-in account: staff, students and parents.
    Task<List<OrganizationNotice>> GetMyNoticesAsync();

    Task<OrganizationNotice?> GetNoticeAsync(int id);
}

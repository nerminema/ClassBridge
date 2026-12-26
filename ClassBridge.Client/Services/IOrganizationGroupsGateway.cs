using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IOrganizationGroupsGateway
{
    Task<OrganizationGroupsView> GetAsync();

    // The organization fills in the starting price; afterwards only the
    // teacher changes it.
    Task<int> CreateAsync(string teacherUserId, SaveGroupRequest request);

    Task UpdateAsync(int groupId, OrganizationGroupDetails details);

    Task SetArchivedAsync(int groupId, bool archived);

    // The group and all its work go to another of the organization's
    // teachers.
    Task ChangeTeacherAsync(int groupId, string teacherUserId);
}

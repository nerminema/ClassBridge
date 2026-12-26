using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

// Any active owner or manager. Money is shown on its own screens.
public interface IOrganizationDashboardGateway
{
    // Every teacher and their open groups, optionally only one subject or term.
    Task<OrganizationProgressView> GetAsync(string? subject = null, string? term = null);

    Task<OrganizationTeacherProgress> GetTeacherAsync(string teacherUserId);
}

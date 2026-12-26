using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IOrganizationContextGateway
{
    // What the signed-in account is inside an organization.
    Task<OrganizationContext> GetMineAsync();
}

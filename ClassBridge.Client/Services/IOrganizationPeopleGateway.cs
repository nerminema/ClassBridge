using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IOrganizationPeopleGateway
{
    Task<OrganizationPeople> GetAsync();

    // Teacher, Assistant or Manager. The password is shown once.
    Task<CreatedStaffAccount> CreateAsync(OrganizationMemberKind kind, NewOrganizationPerson request);

    Task SetActiveAsync(string userId, bool active);

    Task<CreatedStaffAccount> ResetPasswordAsync(string userId);

    Task SetPermissionsAsync(string userId, ManagerPermissions permissions);

    Task SetMaySeeEarningsAsync(string userId, bool allowed);

    Task<OrganizationSettings> GetSettingsAsync();

    Task SaveSettingsAsync(OrganizationSettings settings);
}

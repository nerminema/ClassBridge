using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

// The organization's People screen.

public sealed record OrganizationTeacherItem(
    string UserId,
    string Name,
    string Email,
    bool IsActive,
    bool DisabledByClassBridge,
    bool MaySeeEarnings,
    int Groups,
    int Students);

public sealed record OrganizationAssistantItem(
    string UserId,
    string Name,
    string Email,
    bool IsActive,
    bool DisabledByClassBridge,
    string? TeacherName,
    int Groups);

public sealed record OrganizationManagerItem(
    string UserId,
    string Name,
    string Email,
    bool IsActive,
    bool DisabledByClassBridge,
    bool CanManagePeople,
    bool CanManageGroups,
    bool CanManageMoney,
    bool CanSendAnnouncements);

public sealed record OrganizationPeople(
    List<OrganizationTeacherItem> Teachers,
    List<OrganizationAssistantItem> Assistants,
    // Null for managers: only the owner manages them.
    List<OrganizationManagerItem>? Managers);

public sealed class NewOrganizationPerson
{
    [Required(ErrorMessage = "Enter their name.")]
    [StringLength(100, ErrorMessage = "The name must fit within 100 characters.")]
    public string FullName { get; set; } = "";

    [Required(ErrorMessage = "Enter their email.")]
    [EmailFormat]
    [StringLength(EmailFormatAttribute.MaxLength)]
    public string Email { get; set; } = "";

    // Left empty, one is generated.
    [StringLength(100, ErrorMessage = "The password must fit within 100 characters.")]
    public string? Password { get; set; }

    // Teachers only.
    public bool MaySeeEarnings { get; set; }

    // Managers only.
    public bool CanManagePeople { get; set; }
    public bool CanManageGroups { get; set; }
    public bool CanManageMoney { get; set; }
    public bool CanSendAnnouncements { get; set; }
}

public sealed record ManagerPermissions(
    bool CanManagePeople,
    bool CanManageGroups,
    bool CanManageMoney,
    bool CanSendAnnouncements);

public sealed class OrganizationSettings
{
    [Required(ErrorMessage = "Enter the organization's name.")]
    [StringLength(150)]
    public string Name { get; set; } = "";

    [Required(ErrorMessage = "Enter the address.")]
    [StringLength(300)]
    public string Address { get; set; } = "";

    [Range(1, 1000, ErrorMessage = "Enter how many places you have (1 to 1000).")]
    public int PlacesCount { get; set; } = 1;

    [Required(ErrorMessage = "Enter a phone number.")]
    [PhoneNumber]
    [StringLength(30)]
    public string Phone { get; set; } = "";

    [PhoneNumber]
    [StringLength(30)]
    public string? SecondPhone { get; set; }

    [PhoneNumber]
    [StringLength(30)]
    public string? ThirdPhone { get; set; }
}

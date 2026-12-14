using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

// A teacher creates an assistant account on the spot.
public sealed class CreateStaffAccountRequest
{
    [Required(ErrorMessage = "Enter the assistant's name.")]
    [StringLength(100, ErrorMessage = "The name must fit within 100 characters.")]
    public string FullName { get; set; } = "";

    [Required(ErrorMessage = "Enter the assistant's email.")]
    [EmailFormat]
    [StringLength(EmailFormatAttribute.MaxLength)]
    public string Email { get; set; } = "";

    // Left empty, one is generated.
    [StringLength(100, ErrorMessage = "The password must fit within 100 characters.")]
    public string? Password { get; set; }

    // Every group in the workspace, including ones created later.
    public bool AllGroups { get; set; }

    public List<int> GroupIds { get; set; } = [];
}

// The password is returned once so the teacher can pass it on.
public sealed record CreatedStaffAccount(string Name, string Email, string TemporaryPassword);

public interface IStaffAccountGateway
{
    Task<CreatedStaffAccount> CreateAsync(CreateStaffAccountRequest request);
}

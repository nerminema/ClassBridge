using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ClassBridge.Pages.Account;

// A centre signs up: its owner's account and the organization together.
// The owner creates teachers, assistants and managers afterwards.
[AllowAnonymous]
public class RegisterOrganizationModel(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    RoleManager<IdentityRole> roleManager,
    ApplicationDbContext context) : PageModel
{
    [BindProperty]
    public OrganizationInput Input { get; set; } = new();

    // Signed-in users are sent home by the sign-in page.
    public IActionResult OnGet() =>
        User.Identity?.IsAuthenticated == true ? RedirectToPage("/Account/Login") : Page();

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
        {
            ClearPasswords();
            return Page();
        }

        var email = Input.Email.Trim();
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullName = Input.FullName.Trim(),
            PhoneNumber = Input.Phone.Trim(),
            RequestedRole = AppRoles.Organization,
            RegistrationStatus = 1,
            CreatedAtUtc = DateTime.UtcNow
        };

        // All together: an account never exists without its organization.
        await using var transaction = await context.Database.BeginTransactionAsync();

        var result = await userManager.CreateAsync(user, Input.Password);
        if (!result.Succeeded)
        {
            return Failed(result);
        }

        // Program.cs only seeds roles in Development, so create if missing.
        if (!await roleManager.RoleExistsAsync(AppRoles.Organization))
        {
            await roleManager.CreateAsync(new IdentityRole(AppRoles.Organization));
        }

        var role = await userManager.AddToRoleAsync(user, AppRoles.Organization);
        if (!role.Succeeded)
        {
            return Failed(role);
        }

        var organization = new Organization
        {
            Name = Input.OrganizationName.Trim(),
            Address = Input.Address.Trim(),
            PlacesCount = Input.PlacesCount,
            Phone = Input.Phone.Trim(),
            SecondPhone = Optional(Input.SecondPhone),
            ThirdPhone = Optional(Input.ThirdPhone),
            OwnerUserId = user.Id
        };
        organization.Members.Add(new OrganizationMember
        {
            UserId = user.Id,
            Kind = OrganizationMemberKind.Owner,
            CanManagePeople = true,
            CanManageGroups = true,
            CanManageMoney = true,
            CanSendAnnouncements = true
        });
        context.Organizations.Add(organization);
        await context.SaveChangesAsync();
        await transaction.CommitAsync();

        await signInManager.SignInAsync(user, isPersistent: false);
        return LocalRedirect("/organization/dashboard");
    }

    private PageResult Failed(IdentityResult result)
    {
        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(string.Empty, error.Description);
        }

        ClearPasswords();
        return Page();
    }

    private void ClearPasswords()
    {
        Input.Password = string.Empty;
        Input.ConfirmPassword = string.Empty;
    }

    private static string? Optional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public sealed class OrganizationInput
    {
        [Required(ErrorMessage = "Enter the organization's name.")]
        [StringLength(150)]
        [Display(Name = "Organization name")]
        public string OrganizationName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter the address.")]
        [StringLength(300)]
        [Display(Name = "Address")]
        public string Address { get; set; } = string.Empty;

        [Range(1, 1000, ErrorMessage = "Enter how many places you have (1 to 1000).")]
        [Display(Name = "Number of places")]
        public int PlacesCount { get; set; } = 1;

        [Required(ErrorMessage = "Enter a phone number.")]
        [PhoneNumber]
        [StringLength(30)]
        [Display(Name = "Phone number")]
        public string Phone { get; set; } = string.Empty;

        [PhoneNumber]
        [StringLength(30)]
        [Display(Name = "Second phone (optional)")]
        public string? SecondPhone { get; set; }

        [PhoneNumber]
        [StringLength(30)]
        [Display(Name = "Third phone (optional)")]
        public string? ThirdPhone { get; set; }

        [Required(ErrorMessage = "Enter your full name.")]
        [StringLength(150)]
        [Display(Name = "Your full name")]
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter your email address.")]
        [EmailFormat]
        [StringLength(EmailFormatAttribute.MaxLength)]
        [Display(Name = "Email address")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter a password.")]
        [StringLength(100, MinimumLength = 8,
            ErrorMessage = "Password must be at least 8 characters.")]
        [DataType(DataType.Password)]
        [Display(Name = "Password")]
        public string Password { get; set; } = string.Empty;

        [Required(ErrorMessage = "Confirm your password.")]
        [DataType(DataType.Password)]
        [Display(Name = "Confirm password")]
        [Compare(nameof(Password), ErrorMessage = "Passwords do not match.")]
        public string ConfirmPassword { get; set; } = string.Empty;
    }
}

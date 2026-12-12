using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ClassBridge.Pages.Account;

[AllowAnonymous]
public class RegisterModel : PageModel
{
    // The value stored in AspNetUsers.RegistrationStatus for a new sign-up.
    // Your existing registered Student row has 1 and your seeded user has 0.
    // Change this if 1 isn't the right starting status.
    private const int NewRegistrationStatus = 1;

    // Only these roles can be self-assigned (no Assistant).
    private static readonly string[] AllowedRoles =
        { AppRoles.Student, AppRoles.Parent, AppRoles.Teacher };

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly ApplicationDbContext _context;

    public RegisterModel(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        RoleManager<IdentityRole> roleManager,
        ApplicationDbContext context)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _roleManager = roleManager;
        _context = context;
    }

    [BindProperty]
    public RegisterInput Input { get; set; } = new();

    public IActionResult OnGet()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return LocalRedirect(GetDestination(User));
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!AllowedRoles.Contains(Input.Role))
        {
            ModelState.AddModelError("Input.Role", "Invalid account type.");
        }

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
            PhoneNumber = Input.PhoneNumber.Trim(),
            RequestedRole = Input.Role,
            RegistrationStatus = NewRegistrationStatus,
            CreatedAtUtc = DateTime.UtcNow
        };

        var result = await _userManager.CreateAsync(user, Input.Password);

        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }

            ClearPasswords();
            return Page();
        }

        // Program.cs only seeds roles in Development, so create if missing.
        if (!await _roleManager.RoleExistsAsync(Input.Role))
        {
            await _roleManager.CreateAsync(new IdentityRole(Input.Role));
        }

        var roleResult = await _userManager.AddToRoleAsync(user, Input.Role);

        if (!roleResult.Succeeded)
        {
            // Don't leave an account behind without its role.
            await _userManager.DeleteAsync(user);

            ModelState.AddModelError(
                string.Empty,
                "Could not assign the account type. Please try again.");

            ClearPasswords();
            return Page();
        }

        // Teachers get their own workspace, matching your dev seeder.
        if (Input.Role == AppRoles.Teacher)
        {
            var name = $"{user.FullName} Workspace";

            var workspace = new Workspace
            {
                Name = name.Length > 150 ? name[..150] : name,
                OwnerUserId = user.Id,
                IsActive = true
            };

            workspace.Members.Add(new WorkspaceMember
            {
                UserId = user.Id,
                IsActive = true
            });

            _context.Workspaces.Add(workspace);
            await _context.SaveChangesAsync();
        }

        await _signInManager.SignInAsync(user, isPersistent: false);

        var principal = await _signInManager.CreateUserPrincipalAsync(user);

        return LocalRedirect(GetDestination(principal));
    }

    private static string GetDestination(ClaimsPrincipal principal)
    {
        if (principal.IsInRole(AppRoles.Teacher))
        {
            return "/teacher/dashboard";
        }

        if (principal.IsInRole(AppRoles.Assistant))
        {
            return "/assistant/dashboard";
        }

        if (principal.IsInRole(AppRoles.Student))
        {
            return "/student/dashboard";
        }

        if (principal.IsInRole(AppRoles.Parent))
        {
            return "/parent/dashboard";
        }

        return "/account/access-denied";
    }

    private void ClearPasswords()
    {
        // Don't touch ModelState here, or the validation errors disappear.
        Input.Password = string.Empty;
        Input.ConfirmPassword = string.Empty;
    }

    public sealed class RegisterInput
    {
        [Required(ErrorMessage = "Choose an account type.")]
        public string Role { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter your full name.")]
        [StringLength(150)]
        [Display(Name = "Full name")]
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter your email address.")]
        [ClassBridge.Client.Contracts.EmailFormat]
        [StringLength(ClassBridge.Client.Contracts.EmailFormatAttribute.MaxLength)]
        [Display(Name = "Email address")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter your phone number.")]
        [ClassBridge.Client.Contracts.PhoneNumber]
        [StringLength(30)]
        [Display(Name = "Phone number")]
        public string PhoneNumber { get; set; } = string.Empty;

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
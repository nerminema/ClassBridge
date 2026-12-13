using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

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

        // Students give their parent's number, parents give their child's number.
        var needsLinkedPhone =
            Input.Role == AppRoles.Student || Input.Role == AppRoles.Parent;

        if (needsLinkedPhone)
        {
            if (string.IsNullOrWhiteSpace(Input.LinkedPhoneNumber))
            {
                ModelState.AddModelError(
                    "Input.LinkedPhoneNumber",
                    Input.Role == AppRoles.Student
                        ? "Enter your parent's phone number."
                        : "Enter your child's phone number.");
            }
            else if (MatchKey(Input.LinkedPhoneNumber).Length >= 7
                     && MatchKey(Input.LinkedPhoneNumber) == MatchKey(Input.PhoneNumber))
            {
                ModelState.AddModelError(
                    "Input.LinkedPhoneNumber",
                    "This must be a different number from your own.");
            }
        }
        else
        {
            // Teachers don't use it, so ignore anything posted for it.
            Input.LinkedPhoneNumber = null;
            ModelState.Remove("Input.LinkedPhoneNumber");
        }

        // Students find their parent by phone number, so two Parent/Teacher
        // accounts must never share one (the teacher's "Add parent" page
        // enforces the same rule).
        if ((Input.Role == AppRoles.Parent || Input.Role == AppRoles.Teacher) &&
            !string.IsNullOrWhiteSpace(Input.PhoneNumber) &&
            await ParentOrTeacherUsesPhoneAsync(Input.PhoneNumber))
        {
            ModelState.AddModelError(
                "Input.PhoneNumber",
                "Another parent or teacher account already uses this phone number.");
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

        if (Input.Role == AppRoles.Student)
        {
            // Same rules as the Profile page: the student points at a parent
            // (or teacher) account and the link stays Pending until that
            // account confirms it.
            var parentPhone = Input.LinkedPhoneNumber!.Trim();
            var parentId = await FindParentAccountAsync(parentPhone);

            user.ParentPhoneNumber = parentPhone;
            user.ParentUserId = parentId;
            user.ParentLinkStatus = parentId is null
                ? ParentLinks.None
                : ParentLinks.Pending;
        }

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

        if (Input.Role == AppRoles.Parent)
        {
            await LinkWaitingStudentsAsync(user, Input.LinkedPhoneNumber!);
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

    private async Task<bool> ParentOrTeacherUsesPhoneAsync(string phone)
    {
        var key = MatchKey(phone);

        if (key.Length < 7)
        {
            return false;
        }

        var roleIds = await _context.Roles
            .Where(role => role.Name == AppRoles.Parent
                        || role.Name == AppRoles.Teacher)
            .Select(role => role.Id)
            .ToListAsync();

        return await _context.Users
            .AnyAsync(u => u.PhoneNumber != null
                && u.PhoneNumber
                    .Replace(" ", "")
                    .Replace("-", "")
                    .Replace("(", "")
                    .Replace(")", "")
                    .Replace("+", "")
                    .EndsWith(key)
                && _context.UserRoles.Any(link =>
                    link.UserId == u.Id && roleIds.Contains(link.RoleId)));
    }

    // Finds the one Parent or Teacher account using this number (as Profile does).
    private async Task<string?> FindParentAccountAsync(string phone)
    {
        var key = MatchKey(phone);

        // Too short to be a real number: don't guess.
        if (key.Length < 7)
        {
            return null;
        }

        var roleIds = await _context.Roles
            .Where(role => role.Name == AppRoles.Parent
                        || role.Name == AppRoles.Teacher)
            .Select(role => role.Id)
            .ToListAsync();

        var matches = await _context.Users
            .Where(u => u.PhoneNumber != null
                && u.PhoneNumber
                    .Replace(" ", "")
                    .Replace("-", "")
                    .Replace("(", "")
                    .Replace(")", "")
                    .Replace("+", "")
                    .EndsWith(key)
                && _context.UserRoles.Any(link =>
                    link.UserId == u.Id && roleIds.Contains(link.RoleId)))
            .Select(u => u.Id)
            .Take(2)
            .ToListAsync();

        return matches.Count == 1 ? matches[0] : null;
    }

    // A new parent account picks up students who already entered this parent's
    // number and whose own number matches the child phone the parent typed.
    // The link is only Pending: the parent confirms it on their profile page,
    // exactly like a link the student starts. Students who declined or already
    // have a parent are left alone.
    private async Task LinkWaitingStudentsAsync(ApplicationUser parent, string childPhone)
    {
        var parentKey = MatchKey(parent.PhoneNumber);
        var childKey = MatchKey(childPhone);

        if (parentKey.Length < 7 || childKey.Length < 7)
        {
            return;
        }

        var studentRoleId = await _context.Roles
            .Where(role => role.Name == AppRoles.Student)
            .Select(role => role.Id)
            .FirstOrDefaultAsync();

        if (studentRoleId is null)
        {
            return;
        }

        var students = await _context.Users
            .Where(u => u.Id != parent.Id
                && u.ParentUserId == null
                && u.ParentLinkStatus == ParentLinks.None
                && u.ParentPhoneNumber != null
                && u.PhoneNumber != null
                && u.ParentPhoneNumber
                    .Replace(" ", "")
                    .Replace("-", "")
                    .Replace("(", "")
                    .Replace(")", "")
                    .Replace("+", "")
                    .EndsWith(parentKey)
                && u.PhoneNumber
                    .Replace(" ", "")
                    .Replace("-", "")
                    .Replace("(", "")
                    .Replace(")", "")
                    .Replace("+", "")
                    .EndsWith(childKey)
                && _context.UserRoles.Any(link =>
                    link.UserId == u.Id && link.RoleId == studentRoleId))
            .ToListAsync();

        if (students.Count == 0)
        {
            return;
        }

        foreach (var student in students)
        {
            student.ParentUserId = parent.Id;
            student.ParentLinkStatus = ParentLinks.Pending;
        }

        await _context.SaveChangesAsync();
    }

    // Digits only, last 10: so 01012345678 and +201012345678 match.
    private static string MatchKey(string? phone)
    {
        var digits = new string((phone ?? string.Empty).Where(char.IsDigit).ToArray());

        return digits.Length > 10 ? digits[^10..] : digits;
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

        // Student: the parent's number. Parent: the child's number.
        // Required for those two roles; checked in OnPostAsync.
        [ClassBridge.Client.Contracts.PhoneNumber]
        [StringLength(30)]
        [Display(Name = "Linked phone number")]
        public string? LinkedPhoneNumber { get; set; }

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
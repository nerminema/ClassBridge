using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Data;
using ClassBridge.Models;
using ClassBridge.Services;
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
    private readonly ParentService _parents;

    public RegisterModel(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        RoleManager<IdentityRole> roleManager,
        ApplicationDbContext context,
        ParentService parents)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _roleManager = roleManager;
        _context = context;
        _parents = parents;
    }

    [BindProperty]
    public RegisterInput Input { get; set; } = new();

    // Parents sign up in two steps: their details, then a password once we
    // have looked for the child. "password" is the second step and "back"
    // returns to the first; anything else is the first step.
    [BindProperty]
    public string? Step { get; set; }

    // Show the parent's "create your password" step.
    public bool ChoosingParentPassword { get; private set; }

    // A student already registered with these two phone numbers.
    public bool ChildFound { get; private set; }

    // Set instead of showing a form when a teacher already made the account.
    public bool? ActivationLinkSent { get; private set; }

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
        if (Step == "back")
        {
            ModelState.Clear();
            ClearPasswords();
            return Page();
        }

        if (!AllowedRoles.Contains(Input.Role))
        {
            ModelState.AddModelError("Input.Role", "Invalid account type.");
        }

        var isParent = Input.Role == AppRoles.Parent;
        var isParentDetailsStep = isParent && Step != "password";

        if (isParentDetailsStep)
        {
            // The password is asked for in the next step.
            ModelState.Remove("Input.Password");
            ModelState.Remove("Input.ConfirmPassword");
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
            if (isParent && ModelState.IsValid &&
                await FindInvitedParentAsync() is { } invited)
            {
                ActivationLinkSent = await _parents.SendActivationLinkAsync(
                    invited,
                    $"{Request.Scheme}://{Request.Host}{Request.PathBase}/",
                    HttpContext.RequestAborted);

                ClearPasswords();
                return Page();
            }

            ModelState.AddModelError(
                "Input.PhoneNumber",
                "Another parent or teacher account already uses this phone number.");
        }

        // Tell a parent now, not after they have chosen a password.
        if (isParentDetailsStep && ModelState.IsValid &&
            await _userManager.FindByEmailAsync(Input.Email.Trim()) is not null)
        {
            ModelState.AddModelError(
                "Input.Email",
                "An account already uses this email address. Sign in instead.");
        }

        if (isParent)
        {
            // Wrong details go back to the first step, a wrong password does not.
            ChoosingParentPassword = !ModelState.Any(entry =>
                entry.Value?.Errors.Count > 0 &&
                entry.Key is not ("Input.Password" or "Input.ConfirmPassword"));

            ChildFound = ChoosingParentPassword &&
                await WaitingStudents(Input.PhoneNumber, Input.LinkedPhoneNumber).AnyAsync();
        }

        if (!ModelState.IsValid || isParentDetailsStep)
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

            // A taken email address is fixed on the first step.
            ChoosingParentPassword = isParent && result.Errors.All(error =>
                error.Code.StartsWith("Password", StringComparison.Ordinal));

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

    // A parent account a teacher created that has no password yet. Two things
    // must match, the phone number and either the email address or the number
    // of a child already linked to it, before we email its owner.
    private async Task<ApplicationUser?> FindInvitedParentAsync()
    {
        var id = await FindParentAccountAsync(Input.PhoneNumber);
        var account = id is null ? null : await _userManager.FindByIdAsync(id);

        if (account is null || account.PasswordHash is not null || account.IsDisabled ||
            !await _userManager.IsInRoleAsync(account, AppRoles.Parent) ||
            (await _userManager.GetLoginsAsync(account)).Count > 0)
        {
            return null;
        }

        if (string.Equals(account.Email, Input.Email.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return account;
        }

        var childPhones = await _context.Users
            .Where(u => u.ParentUserId == account.Id)
            .Select(u => u.PhoneNumber)
            .ToListAsync();

        var childKey = MatchKey(Input.LinkedPhoneNumber);

        return childKey.Length >= 7 && childPhones.Any(phone => MatchKey(phone) == childKey)
            ? account
            : null;
    }

    // A new parent account picks up students who already entered this parent's
    // number and whose own number matches the child phone the parent typed.
    // Both sides have named each other, so the link is confirmed at once.
    private async Task LinkWaitingStudentsAsync(ApplicationUser parent, string childPhone)
    {
        var students = await WaitingStudents(parent.PhoneNumber, childPhone).ToListAsync();

        if (students.Count == 0)
        {
            return;
        }

        foreach (var student in students)
        {
            student.ParentUserId = parent.Id;
            student.ParentLinkStatus = ParentLinks.Confirmed;
        }

        await _context.SaveChangesAsync();
    }

    // Students who declined or already have a parent are left alone.
    private IQueryable<ApplicationUser> WaitingStudents(string? parentPhone, string? childPhone)
    {
        var parentKey = MatchKey(parentPhone);
        var childKey = MatchKey(childPhone);

        if (parentKey.Length < 7 || childKey.Length < 7)
        {
            return _context.Users.Where(u => false);
        }

        return _context.Users
            .Where(u => !u.IsDisabled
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
                    link.UserId == u.Id &&
                    _context.Roles.Any(role =>
                        role.Id == link.RoleId && role.Name == AppRoles.Student)));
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
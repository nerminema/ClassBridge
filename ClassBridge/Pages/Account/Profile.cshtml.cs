using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Pages.Account;

[Authorize]
[RequestSizeLimit(3 * 1024 * 1024)]
public class ProfileModel : PageModel
{
    private const long MaxPictureBytes = 2 * 1024 * 1024;

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly ApplicationDbContext _context;
    private readonly DbFileStore _files;

    public ProfileModel(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        ApplicationDbContext context,
        DbFileStore files)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _context = context;
        _files = files;
    }

    // Not [BindProperty]: each handler binds only its own form, so one form's
    // empty fields can never cause validation errors in another.
    public DetailsInput Details { get; set; } = new();

    public PasswordInput PasswordForm { get; set; } = new();

    // Messages that survive a redirect.
    [TempData]
    public string? StatusMessage { get; set; }

    [TempData]
    public string? DetailsStatus { get; set; }

    [TempData]
    public string? PasswordStatus { get; set; }

    [TempData]
    public string? LinkMessage { get; set; }

    // Failure information for the current response.
    public bool DetailsFailed { get; private set; }
    public bool PasswordFailed { get; private set; }
    public List<string> PasswordErrors { get; } = new();

    // Display-only values.
    public string FullName { get; private set; } = string.Empty;
    public string Email { get; private set; } = string.Empty;
    public string AccountType { get; private set; } = string.Empty;
    public string Initial { get; private set; } = "?";
    public string? PictureFileName { get; private set; }
    public bool IsStudent { get; private set; }
    public bool IsParent { get; private set; }
    public string DashboardUrl { get; private set; } = "/";

    // Student side: the confirmed parent account, if any.
    public string? ParentId { get; private set; }
    public string? ParentName { get; private set; }

    // Parent side: students waiting for confirmation, and confirmed students.
    public List<LinkedPerson> PendingRequests { get; } = new();
    public List<LinkedPerson> Children { get; } = new();

    public sealed record LinkedPerson(string Id, string Name);

    public async Task<IActionResult> OnGetAsync()
    {
        var user = await _userManager.GetUserAsync(User);

        if (user is null)
        {
            return Challenge();
        }

        FillDetails(user);
        await LoadDisplayAsync(user);

        return Page();
    }

    // Update phone number and parent phone number.
    public async Task<IActionResult> OnPostDetailsAsync()
    {
        var user = await _userManager.GetUserAsync(User);

        if (user is null)
        {
            return Challenge();
        }

        // Bind and validate only the details form.
        await TryUpdateModelAsync(Details, nameof(Details));

        var isStudent = await _userManager.IsInRoleAsync(user, AppRoles.Student);

        if (isStudent && string.IsNullOrWhiteSpace(Details.ParentPhoneNumber))
        {
            ModelState.AddModelError(
                "Details.ParentPhoneNumber",
                "Enter your parent's phone number.");
        }

        if (!ModelState.IsValid)
        {
            DetailsFailed = true;
            await LoadDisplayAsync(user);
            return Page();
        }

        // Only these fields are copied: role and status can't be tampered with.
        user.PhoneNumber = Details.PhoneNumber.Trim();

        string notice = string.Empty;

        if (isStudent)
        {
            var newParentPhone = Details.ParentPhoneNumber!.Trim();

            // A different number means starting over with a new link.
            var phoneChanged =
                MatchKey(user.ParentPhoneNumber) != MatchKey(newParentPhone);

            user.ParentPhoneNumber = newParentPhone;

            if (phoneChanged)
            {
                user.ParentUserId = null;
                user.ParentLinkStatus = ParentLinks.None;
            }

            // Confirmed and declined links are left alone; otherwise look again.
            if (user.ParentLinkStatus is ParentLinks.None or ParentLinks.Pending)
            {
                var parentId = await FindParentAccountAsync(user, newParentPhone);

                user.ParentUserId = parentId;
                user.ParentLinkStatus = parentId is null
                    ? ParentLinks.None
                    : ParentLinks.Pending;
            }

            if (user.ParentLinkStatus != ParentLinks.Confirmed)
            {
                // Same wording whether or not an account was found.
                notice = " If a parent account uses that number, they will be asked to confirm the link.";
            }
        }

        var result = await _userManager.UpdateAsync(user);

        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }

            DetailsFailed = true;
            await LoadDisplayAsync(user);
            return Page();
        }

        if (isStudent)
        {
            // Teachers can't edit a student's phone, so the copy on the
            // student's class profiles follows what the student saves here.
            var phone = user.PhoneNumber;
            var now = DateTime.UtcNow;

            await _context.Students
                .Where(student => student.UserId == user.Id && student.PhoneNumber != phone)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(student => student.PhoneNumber, phone)
                    .SetProperty(student => student.UpdatedAtUtc, now));
        }

        DetailsStatus = "Details updated successfully." + notice;
        return RedirectToSection("details");
    }

    // Parent side: accept or decline a request, or remove a confirmed link.
    public async Task<IActionResult> OnPostLinkAsync(string? studentId, string? decision)
    {
        var user = await _userManager.GetUserAsync(User);

        if (user is null)
        {
            return Challenge();
        }

        var student = string.IsNullOrWhiteSpace(studentId)
            ? null
            : await _userManager.FindByIdAsync(studentId);

        // Only the account the student pointed at can answer the request.
        if (student is null || student.ParentUserId != user.Id)
        {
            LinkMessage = "That request is no longer available.";
            return RedirectToSection("linked");
        }

        var name = string.IsNullOrWhiteSpace(student.FullName)
            ? "The student"
            : student.FullName;

        if (decision == "accept" && student.ParentLinkStatus == ParentLinks.Pending)
        {
            student.ParentLinkStatus = ParentLinks.Confirmed;
            LinkMessage = $"{name} is now linked to your account.";
        }
        else if ((decision == "decline" && student.ParentLinkStatus == ParentLinks.Pending)
                 || (decision == "remove" && student.ParentLinkStatus == ParentLinks.Confirmed))
        {
            student.ParentUserId = null;
            student.ParentLinkStatus = ParentLinks.Declined;
            LinkMessage = decision == "remove"
                ? $"{name} was removed from your linked students."
                : $"The request from {name} was declined.";
        }
        else
        {
            LinkMessage = "That request is no longer available.";
            return RedirectToSection("linked");
        }

        await _userManager.UpdateAsync(student);

        return RedirectToSection("linked");
    }

    // Change password.
    public async Task<IActionResult> OnPostPasswordAsync()
    {
        var user = await _userManager.GetUserAsync(User);

        if (user is null)
        {
            return Challenge();
        }

        // Bind and validate only the password form.
        await TryUpdateModelAsync(PasswordForm, nameof(PasswordForm));

        if (!ModelState.IsValid)
        {
            foreach (var entry in ModelState)
            {
                foreach (var error in entry.Value.Errors)
                {
                    var message = string.IsNullOrWhiteSpace(error.ErrorMessage)
                        ? error.Exception?.Message ?? "Invalid value."
                        : error.ErrorMessage;

                    if (!PasswordErrors.Contains(message))
                    {
                        PasswordErrors.Add(message);
                    }
                }
            }

            PasswordFailed = true;
            FillDetails(user);
            await LoadDisplayAsync(user);
            return Page();
        }

        var temporary = User.HasClaim(StaffClaims.TempPassword, "1");

        if (temporary && PasswordForm.NewPassword == PasswordForm.CurrentPassword)
        {
            const string same = "Choose a password that differs from the temporary one.";
            ModelState.AddModelError("PasswordForm.NewPassword", same);
            PasswordErrors.Add(same);
            PasswordFailed = true;
            FillDetails(user);
            await LoadDisplayAsync(user);
            return Page();
        }

        var result = await _userManager.ChangePasswordAsync(
            user,
            PasswordForm.CurrentPassword,
            PasswordForm.NewPassword);

        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                var key = error.Code == "PasswordMismatch"
                    ? "PasswordForm.CurrentPassword"
                    : "PasswordForm.NewPassword";

                ModelState.AddModelError(key, error.Description);
                PasswordErrors.Add(error.Description);
            }

            if (PasswordErrors.Count == 0)
            {
                PasswordErrors.Add("The change was rejected without a reason.");
            }

            PasswordFailed = true;
            FillDetails(user);
            await LoadDisplayAsync(user);
            return Page();
        }

        if (temporary)
        {
            await _userManager.RemoveClaimAsync(user, new Claim(StaffClaims.TempPassword, "1"));
        }

        // The security stamp changed, so refresh the cookie to stay signed in.
        await _signInManager.RefreshSignInAsync(user);

        PasswordStatus = "Password changed successfully.";
        return RedirectToSection("password");
    }

    // Upload a new profile picture.
    public async Task<IActionResult> OnPostPictureAsync(IFormFile? picture)
    {
        var user = await _userManager.GetUserAsync(User);

        if (user is null)
        {
            return Challenge();
        }

        string? extension = null;

        if (picture is null || picture.Length == 0)
        {
            ModelState.AddModelError("PictureError", "Choose an image first.");
        }
        else if (picture.Length > MaxPictureBytes)
        {
            ModelState.AddModelError("PictureError", "The image must be 2 MB or smaller.");
        }
        else
        {
            extension = await DetectImageExtensionAsync(picture);

            if (extension is null)
            {
                ModelState.AddModelError(
                    "PictureError", "Use a JPG, PNG or WebP image.");
            }
        }

        if (extension is null)
        {
            FillDetails(user);
            await LoadDisplayAsync(user);
            return Page();
        }

        // The name is generated here; the uploaded file name is never used.
        var fileName = $"{Guid.NewGuid():N}{extension}";
        var key = ProfilePictureStorage.Key(fileName);

        try
        {
            await using var upload = picture!.OpenReadStream();
            await _files.SaveAsync(
                key, upload, MaxPictureBytes, "The image must be 2 MB or smaller.");
        }
        catch (ValidationException exception)
        {
            ModelState.AddModelError("PictureError", exception.Message);
            FillDetails(user);
            await LoadDisplayAsync(user);
            return Page();
        }

        var oldFileName = user.ProfilePictureFileName;
        user.ProfilePictureFileName = fileName;

        var result = await _userManager.UpdateAsync(user);

        if (!result.Succeeded)
        {
            _files.TryDelete(key);

            ModelState.AddModelError(
                "PictureError", "Could not save the picture. Please try again.");

            FillDetails(user);
            await LoadDisplayAsync(user);
            return Page();
        }

        DeletePictureFile(oldFileName);

        StatusMessage = "Your profile picture was updated.";
        return RedirectToPage();
    }

    // Remove the profile picture.
    public async Task<IActionResult> OnPostRemovePictureAsync()
    {
        var user = await _userManager.GetUserAsync(User);

        if (user is null)
        {
            return Challenge();
        }

        var oldFileName = user.ProfilePictureFileName;

        if (oldFileName is not null)
        {
            user.ProfilePictureFileName = null;
            await _userManager.UpdateAsync(user);
            DeletePictureFile(oldFileName);
        }

        StatusMessage = "Your profile picture was removed.";
        return RedirectToPage();
    }

    private IActionResult RedirectToSection(string fragment) =>
        RedirectToPage(
            pageName: null,
            pageHandler: null,
            routeValues: null,
            fragment: fragment);

    private void FillDetails(ApplicationUser user)
    {
        Details = new DetailsInput
        {
            PhoneNumber = user.PhoneNumber ?? string.Empty,
            ParentPhoneNumber = user.ParentPhoneNumber
        };
    }

    private async Task LoadDisplayAsync(ApplicationUser user)
    {
        FullName = user.FullName;
        Email = user.Email ?? string.Empty;
        PictureFileName = user.ProfilePictureFileName;

        Initial = string.IsNullOrWhiteSpace(user.FullName)
            ? "?"
            : user.FullName.Trim()[..1].ToUpperInvariant();

        var roles = await _userManager.GetRolesAsync(user);
        AccountType = string.Join(", ", roles);
        IsStudent = roles.Contains(AppRoles.Student);
        IsParent = roles.Contains(AppRoles.Parent);

        DashboardUrl = roles switch
        {
            _ when roles.Contains(AppRoles.Teacher) => "/teacher/dashboard",
            _ when roles.Contains(AppRoles.Assistant) => "/assistant/dashboard",
            _ when roles.Contains(AppRoles.Student) => "/student/dashboard",
            _ when roles.Contains(AppRoles.Parent) => "/parent/dashboard",
            _ when roles.Contains(AppRoles.Referrer) => "/referrer",
            _ => "/"
        };

        // Student side: show the parent only once they have confirmed.
        if (IsStudent
            && user.ParentLinkStatus == ParentLinks.Confirmed
            && user.ParentUserId is not null)
        {
            var parent = await _userManager.FindByIdAsync(user.ParentUserId);

            if (parent is not null)
            {
                ParentId = parent.Id;
                ParentName = NameOrDefault(parent.FullName, "Parent");
            }
        }

        // Parent side: students who pointed at this account.
        var linked = await _userManager.Users
            .Where(u => u.ParentUserId == user.Id
                && (u.ParentLinkStatus == ParentLinks.Pending
                    || u.ParentLinkStatus == ParentLinks.Confirmed))
            .OrderBy(u => u.FullName)
            .Select(u => new { u.Id, u.FullName, u.ParentLinkStatus })
            .ToListAsync();

        foreach (var item in linked)
        {
            var person = new LinkedPerson(item.Id, NameOrDefault(item.FullName, "Student"));

            if (item.ParentLinkStatus == ParentLinks.Pending)
            {
                PendingRequests.Add(person);
            }
            else
            {
                Children.Add(person);
            }
        }
    }

    // Finds the one Parent or Teacher account that uses this phone number.
    // Returns null when there is no match or more than one.
    private async Task<string?> FindParentAccountAsync(
        ApplicationUser student, string phone)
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

        // Stored numbers may contain spaces, dashes, brackets or a +, so strip
        // them in the query and compare the last digits.
        var matches = await _context.Users
            .Where(u => u.Id != student.Id
                && u.PhoneNumber != null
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

    // Digits only, last 10: so 01012345678 and +201012345678 match.
    private static string MatchKey(string? phone)
    {
        var digits = new string((phone ?? string.Empty).Where(char.IsDigit).ToArray());

        return digits.Length > 10 ? digits[^10..] : digits;
    }

    private static string NameOrDefault(string? name, string fallback) =>
        string.IsNullOrWhiteSpace(name) ? fallback : name.Trim();

    // Checks the file's real content, not its name or declared type.
    private static async Task<string?> DetectImageExtensionAsync(IFormFile file)
    {
        var header = new byte[12];

        await using var stream = file.OpenReadStream();
        var read = await stream.ReadAtLeastAsync(
            header, header.Length, throwOnEndOfStream: false);

        // JPEG
        if (read >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
        {
            return ".jpg";
        }

        // PNG
        if (read >= 8
            && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E
            && header[3] == 0x47 && header[4] == 0x0D && header[5] == 0x0A
            && header[6] == 0x1A && header[7] == 0x0A)
        {
            return ".png";
        }

        // WebP: "RIFF" .... "WEBP"
        if (read >= 12
            && Encoding.ASCII.GetString(header, 0, 4) == "RIFF"
            && Encoding.ASCII.GetString(header, 8, 4) == "WEBP")
        {
            return ".webp";
        }

        return null;
    }

    private void DeletePictureFile(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return;
        }

        _files.TryDelete(ProfilePictureStorage.Key(fileName));
    }

    public sealed class DetailsInput
    {
        [Required(ErrorMessage = "Enter your phone number.")]
        [ClassBridge.Client.Contracts.PhoneNumber]
        [StringLength(30)]
        [Display(Name = "Phone number")]
        public string PhoneNumber { get; set; } = string.Empty;

        [ClassBridge.Client.Contracts.PhoneNumber]
        [StringLength(30)]
        [Display(Name = "Parent's phone number")]
        public string? ParentPhoneNumber { get; set; }
    }

    public sealed class PasswordInput
    {
        [Required(ErrorMessage = "Enter your current password.")]
        [DataType(DataType.Password)]
        [Display(Name = "Current password")]
        public string CurrentPassword { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter a new password.")]
        [StringLength(100, MinimumLength = 8,
            ErrorMessage = "Password must be at least 8 characters.")]
        [DataType(DataType.Password)]
        [Display(Name = "New password")]
        public string NewPassword { get; set; } = string.Empty;

        [Required(ErrorMessage = "Confirm your new password.")]
        [DataType(DataType.Password)]
        [Display(Name = "Confirm new password")]
        [Compare(nameof(NewPassword), ErrorMessage = "Passwords do not match.")]
        public string ConfirmNewPassword { get; set; } = string.Empty;
    }
}
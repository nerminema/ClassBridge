using System.Security.Cryptography;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ClassBridge.Pages;

// What a scanned attendance code opens.
//   c: the code shown in class. Signed out, the student signs in first.
//   p: the same student coming back from signing in.
//   w: the code under a lesson video; it names its student.
[AllowAnonymous]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AttendModel(LessonAttendanceService attendance) : PageModel
{
    // Ties a sign-in pass to the browser that scanned the class code.
    private const string BrowserCookie = "cb-attend";

    public bool Marked { get; private set; }

    public string Message { get; private set; } = string.Empty;

    public string? LessonTitle { get; private set; }

    public string? StudentName { get; private set; }

    public async Task<IActionResult> OnGetAsync(string? c, string? p, string? w)
    {
        if (w is not null)
        {
            return attendance.ReadWatchCode(w) is { } watched
                ? Show(await attendance.ScanWatchCodeAsync(watched.LessonId, watched.UserId))
                : Show("This code has expired. Open the lesson again for a new one.");
        }

        var lessonId = c is not null
            ? attendance.ReadClassCode(c)
            : p is not null
                ? attendance.ReadSignInPass(p, Request.Cookies[BrowserCookie])
                : null;

        if (lessonId is not { } lesson)
        {
            return Show(c is null && p is null
                ? "Scan the attendance code your teacher shows."
                : "This code has expired. Scan the code on the screen again.");
        }

        if (User.Identity?.IsAuthenticated != true)
        {
            return SignInFirst(lesson);
        }

        if (!User.IsInRole(AppRoles.Student))
        {
            return Show("Only students mark their attendance with this code.");
        }

        Response.Cookies.Delete(BrowserCookie);
        return Show(await attendance.ScanInClassAsync(User, lesson));
    }

    private IActionResult SignInFirst(int lessonId)
    {
        var key = Request.Cookies[BrowserCookie] ??
                  Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

        Response.Cookies.Append(BrowserCookie, key, new CookieOptions
        {
            HttpOnly = true,
            Secure = Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            IsEssential = true,
            MaxAge = TimeSpan.FromMinutes(10)
        });

        var back = $"/attend?p={Uri.EscapeDataString(attendance.CreateSignInPass(lessonId, key))}";
        return LocalRedirect($"/account/login?ReturnUrl={Uri.EscapeDataString(back)}");
    }

    private PageResult Show(LessonScan scan)
    {
        Marked = scan.Marked;
        Message = scan.Message;
        LessonTitle = scan.LessonTitle;
        StudentName = scan.StudentName;
        return Page();
    }

    private PageResult Show(string message)
    {
        Message = message;
        return Page();
    }
}

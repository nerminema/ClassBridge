using ClassBridge.Components;
using ClassBridge.Data;
using ClassBridge.Models;
using ClassBridge.Services;
using ClassBridge.Services.Payments;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ClassBridge.Client.Services;
var builder = WebApplication.CreateBuilder(args);

// Blazor components and authentication state.
builder.Services
    .AddRazorComponents()
    .AddInteractiveServerComponents()
    // The default of 32 KB drops the connection when a teacher corrects
    // the text of a long question file before importing it.
    .AddHubOptions(options => options.MaximumReceiveMessageSize = 1_500_000)
    .AddInteractiveWebAssemblyComponents()
    .AddAuthenticationStateSerialization(options =>
        options.SerializationCallback = FullNameClaims.Serialize);

// Razor Pages and API controllers.
builder.Services.AddRazorPages();
builder.Services.AddSingleton<
    Microsoft.AspNetCore.Mvc.DataAnnotations.IValidationAttributeAdapterProvider,
    PatternClientValidation>();
builder.Services
    .AddControllers()
    .AddApplicationPart(
        typeof(ClassBridge.Controllers.StudentsController).Assembly);

// SQL Server database.
var connectionString = builder.Configuration
    .GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException(
        "Connection string 'DefaultConnection' is missing.");

builder.Services.AddDbContextFactory<ApplicationDbContext>(options =>
{
    options.UseSqlServer(connectionString);
});

// Identity users and roles.
builder.Services
    .AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.User.RequireUniqueEmail = true;

        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;

        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan =
            TimeSpan.FromMinutes(15);
    })
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddClaimsPrincipalFactory<FullNameClaims>()
    .AddDefaultTokenProviders();

// Identity application cookie.
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/account/login";
    options.AccessDeniedPath = "/account/access-denied";

    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;

    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;
});

// Re-check the security stamp every minute, so an account an admin
// disables (or whose role changes) is signed out quickly.
builder.Services.Configure<SecurityStampValidatorOptions>(options =>
    options.ValidationInterval = TimeSpan.FromMinutes(1));

// Authorization.
builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();

// Antiforgery header for API requests.
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
});

// Application services.
builder.Services.AddScoped<GroupService>();
// Swap FakePaymentGateway for a real provider before going live.
builder.Services.AddScoped<IPaymentGateway, FakePaymentGateway>();
builder.Services.AddScoped<GroupJoinService>();
builder.Services.AddScoped<FamilyPaymentService>();
// Uploaded files (materials, homework, profile pictures) live in the database.
builder.Services.AddSingleton<DbFileStore>();
builder.Services.AddSingleton<HomeworkFileStorage>();
builder.Services.AddHostedService<StoredFileImporter>();
builder.Services.AddScoped<QuizResultsService>();
builder.Services.AddHostedService<QuizResultsPublisher>();
builder.Services.AddHttpClient("ClassBridgeForms").RemoveAllLoggers();
builder.Services.AddSingleton(sp => new FormsReader(sp.GetRequiredService<IHttpClientFactory>()));
TeacherGoogle.Register(builder.Services, builder.Configuration);
builder.Services.AddHostedService<GoogleFormsSync>();
builder.Services.AddHostedService<SubscriptionReminderService>();
builder.Services.AddHostedService<NotificationScheduleService>();
builder.Services.AddHostedService<VideoTranscodeService>();
// Rates for showing prices in a visitor's own currency (cb-money.js).
builder.Services.AddHttpClient(nameof(ExchangeRates), http => http.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddSingleton<ExchangeRates>();
builder.Services.AddHostedService(services => services.GetRequiredService<ExchangeRates>());
builder.Services.AddHostedService<ClassBridge.Services.Ebooks.EbookProcessingService>();
builder.Services.AddScoped<ClassBridge.Services.Ebooks.EbookAiMarker>();
builder.Services.AddScoped<ClassBridge.Services.Ebooks.EbookUploadAdvisor>();
builder.Services.AddScoped<ClassBridge.Services.Ebooks.EbookService>();
builder.Services.AddScoped<IEbookGateway, ClassBridge.Services.Ebooks.ServerEbookGateway>();
builder.Services.AddScoped<StudentWorkService>();
builder.Services.AddScoped<StudentProgressService>();
builder.Services.AddScoped<IStudentWorkGateway, ServerStudentWorkGateway>();
builder.Services.AddScoped<IGroupGateway, ServerGroupGateway>();
builder.Services.AddScoped<StudentService>();
builder.Services.AddScoped<IStudentWarningGateway, StudentWarningService>();
builder.Services.AddScoped<EarningsService>();
builder.Services.AddScoped<IEarningsGateway>(services => services.GetRequiredService<EarningsService>());
builder.Services.AddScoped<IStudentMistakesGateway, StudentMistakesService>();
builder.Services.AddScoped<IStaffChatGateway, StaffChatService>();
builder.Services.AddScoped<IStudentAnnouncementsGateway, StudentAnnouncementsService>();
builder.Services.AddScoped<IGroupPerformanceGateway, GroupPerformanceService>();
builder.Services.AddScoped<IStudentGateway, ServerStudentGateway>();
builder.Services.AddScoped<WorkspaceService>();
builder.Services.AddScoped<IWorkspaceGateway, ServerWorkspaceGateway>();
builder.Services.AddScoped<ParentService>();
builder.Services.AddScoped<ParentLinkRequestService>();
builder.Services.AddScoped<IParentGateway, ServerParentGateway>();
builder.Services.AddScoped<AdminService>();
builder.Services.AddScoped<IAdminGateway, ServerAdminGateway>();
builder.Services.AddScoped<SiteSearchService>();

// AI features. The key is the one an admin saved in the admin panel; without
// it, the one from user-secrets / environment (OpenRouter:ApiKey).
builder.Services.Configure<ClassBridge.Services.Ai.OpenRouterOptions>(builder.Configuration.GetSection("OpenRouter"));
builder.Services.AddSingleton<ClassBridge.Services.Ai.AiKeyStore>();
builder.Services.AddHttpClient<ClassBridge.Services.Ai.OpenRouterClient>(client =>
{
    client.BaseAddress = new Uri("https://openrouter.ai/api/v1/");
    client.Timeout = TimeSpan.FromSeconds(90);
}).RemoveAllLoggers();
builder.Services.AddScoped<ClassBridge.Services.Ai.TeacherActivityService>();
builder.Services.AddScoped<ClassBridge.Services.Ai.TeacherProfileService>();
builder.Services.AddScoped<ClassBridge.Services.Ai.AssistantTools>();
builder.Services.AddScoped<ServerAiAssistantGateway>();
builder.Services.AddScoped<ServerStudentAssistantGateway>();
builder.Services.AddScoped<ClassBridge.Services.Ai.StudentConductService>();
builder.Services.AddScoped<IAiAssistantGateway, RoleAiAssistantGateway>();
builder.Services.AddScoped<ReferralService>();
builder.Services.AddScoped<IReferralGateway, ServerReferralGateway>();
builder.Services.AddScoped<AssignmentService>();
builder.Services.AddScoped<IAssignmentGateway, ServerAssignmentGateway>();
builder.Services.AddScoped<AssignmentMaterialService>();
builder.Services.AddScoped<SubmissionService>();
builder.Services.AddScoped<ISubmissionGateway, ServerSubmissionGateway>();
builder.Services.AddScoped<ITeacherOverviewGateway, ServerTeacherOverviewGateway>();
builder.Services.AddScoped<IStaffAccountGateway, ServerStaffAccountGateway>();
builder.Services.AddScoped<IOrganizationContextGateway, ServerOrganizationContextGateway>();
builder.Services.AddScoped<IOrganizationPeopleGateway, OrganizationPeopleService>();
builder.Services.AddScoped<GroupHandoverService>();
builder.Services.AddScoped<IOrganizationGroupsGateway, OrganizationGroupsService>();
builder.Services.AddScoped<IOrganizationDashboardGateway, OrganizationDashboardService>();
builder.Services.AddScoped<IOrganizationMoneyGateway, OrganizationMoneyService>();
builder.Services.AddScoped<IGroupPriceRequestGateway, GroupPriceRequestService>();
builder.Services.AddScoped<IOrganizationAnnouncementGateway, OrganizationAnnouncementService>();
builder.Services.AddScoped<QuizService>();
builder.Services.AddScoped<IQuizGateway, ServerQuizGateway>();
builder.Services.AddScoped<QuizQuestionService>();
builder.Services.AddScoped<IQuizQuestionGateway, ServerQuizQuestionGateway>();
builder.Services.AddScoped<QuizAttemptService>();
builder.Services.AddScoped<QuizRemarkService>();
// Open camera quizzes: the videos are files on disk, not in the database.
builder.Services.AddSingleton<QuizRecordingFiles>();
builder.Services.AddScoped<QuizRecordingService>();
builder.Services.AddScoped<IQuizAttemptGateway, ServerQuizAttemptGateway>();
builder.Services.AddScoped<QuestionBankService>();
builder.Services.AddScoped<IQuestionBankGateway, ServerQuestionBankGateway>();
builder.Services.AddScoped<QuestionBankImportService>();
builder.Services.AddScoped<IQuestionBankImportGateway, ServerQuestionBankImportGateway>();
builder.Services.AddScoped<AttemptReviewService>();
builder.Services.AddScoped<IAttemptReviewGateway, ServerAttemptReviewGateway>();
builder.Services.AddScoped<GradebookService>();
builder.Services.AddScoped<IGradebookGateway, ServerGradebookGateway>();
builder.Services.AddScoped<GradePublishService>();
builder.Services.AddScoped<IGradePublishGateway, ServerGradePublishGateway>();
builder.Services.AddScoped<GradeRevisionService>();
builder.Services.AddScoped<IGradeRevisionGateway, ServerGradeRevisionGateway>();
builder.Services.AddScoped<QuizPublishService>();
builder.Services.AddScoped<IQuizPublishGateway, ServerQuizPublishGateway>();
builder.Services.AddScoped<SessionService>();
builder.Services.AddScoped<ISessionGateway, ServerSessionGateway>();
builder.Services.AddScoped<LessonService>();
builder.Services.AddScoped<ILessonGateway, ServerLessonGateway>();
builder.Services.AddScoped<MaterialService>();
builder.Services.AddScoped<IMaterialGateway, ServerMaterialGateway>();
builder.Services.AddScoped<AnnouncementService>();
builder.Services.AddScoped<IAnnouncementGateway, ServerAnnouncementGateway>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<INotificationGateway, ServerNotificationGateway>();
builder.Services.AddScoped<NotificationPreferenceService>();
builder.Services.AddScoped<INotificationPreferenceGateway, ServerNotificationPreferenceGateway>();
builder.Services.AddScoped<NotificationEmailSender>();
builder.Services.AddScoped<NotificationDeliveryService>();
builder.Services.AddScoped<INotificationDeliveryGateway, ServerNotificationDeliveryGateway>();
builder.Services.AddScoped<ConversationService>();
builder.Services.AddScoped<IConversationGateway, ServerConversationGateway>();
builder.Services.AddScoped<ComplaintService>();
builder.Services.AddScoped<IComplaintGateway, ServerComplaintGateway>();
builder.Services.AddScoped<AttendanceService>();
builder.Services.AddScoped<IAttendanceGateway, ServerAttendanceGateway>();
builder.Services.AddScoped<LessonAttendanceService>();
builder.Services.AddScoped<ILessonAttendanceGateway, ServerLessonAttendanceGateway>();
builder.Services.AddScoped<MessagingLimitService>();
builder.Services.AddScoped<IMessagingLimitGateway, ServerMessagingLimitGateway>();

// Email sending.
builder.Services.AddClassBridgeEmail(builder.Configuration);

// Build after registering all services.
var app = builder.Build();

// Development only: bring the database up to date, then seed it. A live site
// is updated by hand, so no migration runs there unchecked.
if (app.Environment.IsDevelopment())
{
    await using var scope = app.Services.CreateAsyncScope();

    // Creates the database if it is missing and applies pending migrations.
    await scope.ServiceProvider
        .GetRequiredService<ApplicationDbContext>()
        .Database.MigrateAsync();

    await IdentitySeeder.SeedAsync(
        scope.ServiceProvider,
        app.Configuration);

    var context = scope.ServiceProvider
        .GetRequiredService<ApplicationDbContext>();

    var userManager = scope.ServiceProvider
        .GetRequiredService<UserManager<ApplicationUser>>();

    var teachers = await userManager.GetUsersInRoleAsync(
        AppRoles.Teacher);

    // Organization teachers get their workspace from the organization.
    var organizationAccounts = (await context.OrganizationMembers
            .Select(member => member.UserId)
            .ToListAsync())
        .ToHashSet();

    foreach (var teacher in teachers.Where(item => !organizationAccounts.Contains(item.Id)))
    {
        var workspace = await context.Workspaces
            .Include(item => item.Members)
            .Where(item => item.OwnerUserId == teacher.Id)
            .OrderBy(item => item.Id)
            .FirstOrDefaultAsync();

        if (workspace is null)
        {
            var displayName =
                string.IsNullOrWhiteSpace(teacher.FullName)
                    ? "Teacher"
                    : teacher.FullName.Trim();

            var name = $"{displayName} Workspace";

            workspace = new Workspace
            {
                Name = name.Length > 150 ? name[..150] : name,
                OwnerUserId = teacher.Id,
                IsActive = true
            };

            context.Workspaces.Add(workspace);
        }

        // Preserve existing memberships and their active status.
        if (!workspace.Members.Any(member =>
                member.UserId == teacher.Id))
        {
            workspace.Members.Add(new WorkspaceMember
            {
                UserId = teacher.Id,
                IsActive = true
            });
        }
    }

    await context.SaveChangesAsync();
}

// Error handling and development tools.
if (app.Environment.IsDevelopment())
{
    app.UseWebAssemblyDebugging();
}
else
{
    app.UseExceptionHandler(
        "/Error",
        createScopeForErrors: true);

    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute(
    "/not-found",
    createScopeForStatusCodePages: true);

app.UseHttpsRedirection();

// Authentication and authorization middleware.
app.UseAuthentication();
app.UseAuthorization();
// A teacher-set password is only for the first sign-in: pages wait until
// the assistant has chosen their own.
app.Use(async (context, next) =>
{
    if (HttpMethods.IsGet(context.Request.Method) &&
        context.User.HasClaim(StaffClaims.TempPassword, "1") &&
        !context.Request.Path.StartsWithSegments("/account") &&
        context.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.Redirect("/account/profile#password");
        return;
    }
    await next();
});
app.UseAntiforgery();

// Application endpoints.
app.MapStaticAssets();

// Map API controller routes.
app.MapControllers();

// Map account pages.
app.MapRazorPages();

// Serve profile pictures to signed-in users only (bytes are in the database).
app.MapGet("/profile-pictures/{fileName}", (
    string fileName,
    HttpContext http,
    DbFileStore files) =>
{
    // Only names we generate ourselves are allowed (blocks path tricks).
    if (!System.Text.RegularExpressions.Regex.IsMatch(
            fileName, @"^[a-f0-9]{32}\.(jpg|png|webp)$"))
    {
        return Results.NotFound();
    }

    var stream = files.Open(ProfilePictureStorage.Key(fileName));

    if (stream is null)
    {
        return Results.NotFound();
    }

    http.Response.Headers["X-Content-Type-Options"] = "nosniff";
    http.Response.Headers.CacheControl = "private, max-age=86400";

    return Results.File(stream, ProfilePictureStorage.ContentType(fileName));
})
.RequireAuthorization();

// The sign-in page lights the circle of the account type once an email is
// typed. Only Teacher, Student or Parent is ever answered, and each visitor
// is limited to 30 lookups a minute so this cannot be used to list accounts.
var roleHints = new System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime Window, int Count)>();
app.MapGet("/account/role-hint", async (
    string? email,
    HttpContext http,
    UserManager<ApplicationUser> userManager) =>
{
    http.Response.Headers.CacheControl = "no-store";
    email = email?.Trim();

    if (string.IsNullOrEmpty(email) || email.Length > 254 ||
        !System.Text.RegularExpressions.Regex.IsMatch(email, @"^[^\s@]+@[^\s@]+\.[^\s@]+$"))
    {
        return Results.Json(new { role = (string?)null });
    }

    var key = (http.Connection.RemoteIpAddress?.ToString() ?? "?");
    var now = DateTime.UtcNow;
    var state = roleHints.AddOrUpdate(key, (now, 1),
        (_, old) => now - old.Window > TimeSpan.FromMinutes(1) ? (now, 1) : (old.Window, old.Count + 1));

    if (state.Count > 30)
    {
        return Results.StatusCode(StatusCodes.Status429TooManyRequests);
    }

    var user = await userManager.FindByEmailAsync(email);
    string? role = null;

    if (user is not null && !user.IsDisabled)
    {
        var roles = await userManager.GetRolesAsync(user);
        role = roles.Contains(AppRoles.Teacher) || roles.Contains(AppRoles.Assistant) ? "Teacher"
            : roles.Contains(AppRoles.Student) ? "Student"
            : roles.Contains(AppRoles.Parent) ? "Parent"
            : null;
    }

    return Results.Json(new { role });
}).AllowAnonymous();

// The signed-in user's own picture (used by the top-bar avatar).
app.MapGet("/profile-pictures/me", async (
    HttpContext http,
    UserManager<ApplicationUser> userManager,
    DbFileStore files) =>
{
    http.Response.Headers["X-Content-Type-Options"] = "nosniff";

    // Re-check on every load so a new picture shows up straight away.
    http.Response.Headers.CacheControl = "private, no-cache";

    var user = await userManager.GetUserAsync(http.User);
    var fileName = user?.ProfilePictureFileName;

    if (!string.IsNullOrEmpty(fileName) &&
        files.Open(ProfilePictureStorage.Key(fileName)) is { } stream)
    {
        return Results.File(stream, ProfilePictureStorage.ContentType(fileName));
    }

    // No picture: return an empty transparent image so the initials show through.
    return Results.Content(
        "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"1\" height=\"1\"/>",
        "image/svg+xml");
})
.RequireAuthorization();

// Map Blazor components.
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(
        typeof(ClassBridge.Client._Imports).Assembly);

// Start the application after mapping all endpoints.
app.Run();
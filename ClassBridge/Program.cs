using ClassBridge.Components;
using ClassBridge.Data;
using ClassBridge.Models;
using ClassBridge.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ClassBridge.Client.Services;
var builder = WebApplication.CreateBuilder(args);

// Blazor components and authentication state.
builder.Services
    .AddRazorComponents()
    .AddInteractiveServerComponents()
    .AddInteractiveWebAssemblyComponents()
    .AddAuthenticationStateSerialization();

// Razor Pages and API controllers.
builder.Services.AddRazorPages();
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

// Authorization.
builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();

// Application services.
builder.Services.AddScoped<StudentService>();

// Antiforgery header for API requests.
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
});
builder.Services.AddScoped<StudentService>();
builder.Services.AddScoped<IStudentGateway, ServerStudentGateway>();
builder.Services.AddScoped<SessionService>();
builder.Services.AddScoped<ISessionGateway, ServerSessionGateway>();
builder.Services.AddScoped<LessonService>();
builder.Services.AddScoped<ILessonGateway, ServerLessonGateway>();
builder.Services.AddScoped<MaterialService>();
builder.Services.AddScoped<IMaterialGateway, ServerMaterialGateway>();
builder.Services.AddScoped<AnnouncementService>();
builder.Services.AddScoped<IAnnouncementGateway, ServerAnnouncementGateway>();


// Build after registering all services.
builder.Services.AddClassBridgeEmail(builder.Configuration);
var app = builder.Build();

// Development seed data.
// Apply database migrations before running the application.
if (app.Environment.IsDevelopment())
{
    await using var scope = app.Services.CreateAsyncScope();

    await IdentitySeeder.SeedAsync(
        scope.ServiceProvider,
        app.Configuration);

    var context = scope.ServiceProvider
        .GetRequiredService<ApplicationDbContext>();

    var userManager = scope.ServiceProvider
        .GetRequiredService<UserManager<ApplicationUser>>();

    var teachers = await userManager.GetUsersInRoleAsync(
        AppRoles.Teacher);

    foreach (var teacher in teachers)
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
app.UseAntiforgery();

// Application endpoints.
app.MapStaticAssets();

// Map API controller routes.
app.MapControllers();

// Map account pages.
app.MapRazorPages();

// Map Blazor components.
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(
        typeof(ClassBridge.Client._Imports).Assembly);

// Start the application after mapping all endpoints.
app.Run();

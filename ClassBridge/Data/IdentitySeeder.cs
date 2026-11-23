using Microsoft.AspNetCore.Identity;

namespace ClassBridge.Data;

public static class IdentitySeeder
{
    public static async Task SeedAsync(
        IServiceProvider services,
        IConfiguration configuration)
    {
        var roleManager =
            services.GetRequiredService<RoleManager<IdentityRole>>();

        var userManager =
            services.GetRequiredService<UserManager<ApplicationUser>>();

        // Create missing roles.
        foreach (var role in AppRoles.All)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                var result = await roleManager.CreateAsync(
                    new IdentityRole(role));

                EnsureSucceeded(result, $"Create role {role}");
            }
        }

        // Creating the first teacher requires an explicit setting.
        var settings = configuration.GetSection("BootstrapTeacher");

        if (!settings.GetValue<bool>("Enabled"))
        {
            return;
        }

        var email = settings["Email"]?.Trim();
        var fullName = settings["FullName"]?.Trim();

        if (string.IsNullOrWhiteSpace(email) ||
            string.IsNullOrWhiteSpace(fullName))
        {
            throw new InvalidOperationException(
                "BootstrapTeacher Email and FullName are required.");
        }

        var user = await userManager.FindByEmailAsync(email);

        if (user is null)
        {
            var password = settings["Password"];

            if (string.IsNullOrWhiteSpace(password))
            {
                throw new InvalidOperationException(
                    "BootstrapTeacher Password is required.");
            }

            user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                FullName = fullName
            };

            var result = await userManager.CreateAsync(user, password);

            EnsureSucceeded(result, "Create bootstrap teacher");
        }

        // Existing passwords are never changed by this seeder.
        if (!await userManager.IsInRoleAsync(user, AppRoles.Teacher))
        {
            var result = await userManager.AddToRoleAsync(
                user,
                AppRoles.Teacher);

            EnsureSucceeded(result, "Assign Teacher role");
        }
    }

    private static void EnsureSucceeded(
        IdentityResult result,
        string operation)
    {
        if (result.Succeeded)
        {
            return;
        }

        var errors = string.Join(
            "; ",
            result.Errors.Select(error => error.Description));

        throw new InvalidOperationException(
            $"{operation} failed: {errors}");
    }
}
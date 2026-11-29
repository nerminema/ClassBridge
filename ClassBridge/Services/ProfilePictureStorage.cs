namespace ClassBridge.Services;

public static class ProfilePictureStorage
{
    public static string GetFolder(IWebHostEnvironment environment) =>
        Path.Combine(environment.ContentRootPath, "App_Data", "profile-pictures");
}
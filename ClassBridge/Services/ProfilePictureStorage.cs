namespace ClassBridge.Services;

// Profile pictures are stored in the database (StoredFiles, see DbFileStore).
public static class ProfilePictureStorage
{
    public static string Key(string fileName) =>
        DbFileStore.Key(DbFileStore.ProfilePicturesArea, null, fileName);

    public static string ContentType(string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            _ => "image/jpeg"
        };

    // Where pictures were kept before they moved into the database; only the
    // one-time import (StoredFileImporter) reads it now.
    public static string LegacyFolder(IWebHostEnvironment environment) =>
        Path.Combine(environment.ContentRootPath, "App_Data", "profile-pictures");
}

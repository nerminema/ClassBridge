namespace ClassBridge.Data;

// The bytes of an uploaded file (lesson material, homework file or profile
// picture), kept in the database. The Content column (varbinary(max)) is a
// shadow property that EF never loads: DbFileStore reads and writes it in
// chunks with plain SQL so large videos are never held in memory whole.
public sealed class StoredFile
{
    public long Id { get; set; }

    // "materials/{workspaceId}/{storedName}", "homework/{workspaceId}/{storedName}"
    // or "profile-pictures/{fileName}". See DbFileStore.Key.
    public string Key { get; set; } = string.Empty;

    // -1 while an upload is still being written; the full size once done.
    public long Length { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}

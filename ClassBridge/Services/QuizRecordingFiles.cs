namespace ClassBridge.Services;

// The video files of open camera quizzes, on this server's disk. They are
// not kept in the database like other uploads: at about 1 MB a minute for
// each student they would soon fill the 10 GB SQL Server Express allows.
// "QuizRecordings:Folder" in the settings moves them elsewhere. Back the
// folder up together with the database.
public sealed class QuizRecordingFiles
{
    private readonly string _root;

    public QuizRecordingFiles(IConfiguration configuration, IWebHostEnvironment environment)
    {
        var folder = configuration["QuizRecordings:Folder"];

        _root = string.IsNullOrWhiteSpace(folder)
            ? Path.Combine(environment.ContentRootPath, "App_Data", "quiz-recordings")
            : Path.GetFullPath(folder, environment.ContentRootPath);
    }

    // Writes one piece at its place in the recording, so a piece sent twice
    // lands on itself. False when the file is shorter than that place: the
    // pieces before it are missing.
    public async Task<bool> WriteAsync(
        int workspaceId,
        int attemptId,
        int recordingId,
        string contentType,
        long offset,
        ReadOnlyMemory<byte> piece,
        CancellationToken cancellationToken = default)
    {
        var path = PathOf(workspaceId, attemptId, recordingId, contentType);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        await using var file = new FileStream(
            path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read, 4096, useAsync: true);

        if (offset > file.Length)
        {
            return false;
        }

        file.Position = offset;
        await file.WriteAsync(piece, cancellationToken);

        return true;
    }

    // Null when nothing was written. Seekable, and readable while the
    // recording is still growing.
    public Stream? OpenRead(int workspaceId, int attemptId, int recordingId, string contentType)
    {
        var path = PathOf(workspaceId, attemptId, recordingId, contentType);

        return File.Exists(path)
            ? new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 64 * 1024, useAsync: true)
            : null;
    }

    // An attempt's recordings follow it when its group changes teacher.
    public void CopyAttempt(int fromWorkspaceId, int toWorkspaceId, int attemptId)
    {
        var source = FolderOf(fromWorkspaceId, attemptId);

        if (!Directory.Exists(source))
        {
            return;
        }

        var target = FolderOf(toWorkspaceId, attemptId);
        Directory.CreateDirectory(target);

        foreach (var file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        }
    }

    // A leftover folder is harmless, so this never fails the caller.
    public void TryDeleteAttempt(int workspaceId, int attemptId)
    {
        try
        {
            var folder = FolderOf(workspaceId, attemptId);

            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    // Built from numbers only, so no request can name a path.
    private string FolderOf(int workspaceId, int attemptId) =>
        Path.Combine(_root, workspaceId.ToString(), attemptId.ToString());

    private string PathOf(int workspaceId, int attemptId, int recordingId, string contentType) =>
        Path.Combine(
            FolderOf(workspaceId, attemptId),
            recordingId + (contentType == "video/mp4" ? ".mp4" : ".webm"));
}

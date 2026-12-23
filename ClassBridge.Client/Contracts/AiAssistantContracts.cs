namespace ClassBridge.Client.Contracts;

public sealed class AiShortcut
{
    public string Key { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    // A group or person name, shown under the label.
    public string? Detail { get; set; }

    public string Icon { get; set; } = "dashboard";

    // Sent to the assistant when the shortcut is clicked.
    public string Prompt { get; set; } = string.Empty;

    // "Usually today", "Almost every day", ... Null for starter shortcuts.
    public string? Reason { get; set; }
}

public sealed class AiChatEntry
{
    // "teacher", "assistant" or "notice".
    public string Role { get; set; } = "assistant";

    public string Text { get; set; } = string.Empty;

    // What the assistant looked at or did to answer, for transparency.
    public List<string> Steps { get; set; } = [];

    public List<AiPendingAction> Actions { get; set; } = [];

    public List<AiLink> Links { get; set; } = [];

    // The things a "list ..." question found, shown as links under the answer.
    public List<AiLink> Items { get; set; } = [];

    // File names the teacher attached to this message.
    public List<string> Attachments { get; set; } = [];
}

// A file the teacher attached in the chat. The file stays on the server; the
// assistant only learns its number, name and size.
public sealed class AiAttachment
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public long SizeBytes { get; set; }
}

public static class AiAttachmentLimits
{
    // Photos, PDFs and documents. Lesson videos are uploaded on the lesson page.
    public const long MaxBytes = 50L * 1024 * 1024;

    public const int MaxFiles = 5;

    public const string Accept = ".pdf,.doc,.docx,.ppt,.pptx,.xls,.xlsx,.txt,.png,.jpg,.jpeg";
}

public sealed class AiPendingAction
{
    public string Id { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    // Everything that will be saved or sent, for the teacher to check.
    public string Details { get; set; } = string.Empty;

    // "pending", "done", "declined" or "failed".
    public string Status { get; set; } = "pending";

    public string? Result { get; set; }
}

public sealed class AiLink
{
    public string Label { get; set; } = string.Empty;

    public string Route { get; set; } = string.Empty;

    // For list items: what kind of thing it is ("Quizzes", "Students"...).
    public string? Kind { get; set; }
}

// Thrown by the assistant when an admin has switched it off.
public sealed class AiMaintenanceException() : Exception("The AI assistant is under maintenance.");

public sealed class AiAssistantHome
{
    // Switched off by an admin: nothing else here is filled in.
    public bool UnderMaintenance { get; set; }

    public bool IsConfigured { get; set; }

    // The name of the person using the assistant (a teacher or a student).
    public string TeacherName { get; set; } = string.Empty;

    // The student assistant is smaller: no file attachments, no learned style.
    public bool IsStudent { get; set; }

    public bool CanAttach { get; set; }

    public List<AiAttachment> Attachments { get; set; } = [];

    public List<AiShortcut> Shortcuts { get; set; } = [];

    public List<AiChatEntry> Transcript { get; set; } = [];

    public string? StyleSummary { get; set; }

    public List<string> Memory { get; set; } = [];
}

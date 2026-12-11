using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

public static class MessagingLimitDefaults
{
    public const int DailyLimit = 20;

    public const int MaxDailyLimit = 500;
}

// One student or parent in the limits screen (SCR-74).
public class MessagingLimitUserRow
{
    public string UserId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    // Student or Parent.
    public string Role { get; set; } = string.Empty;

    public string? Detail { get; set; }

    // The limit that applies today (the exception if there is one, otherwise the default).
    public int DailyLimit { get; set; }

    public bool HasException { get; set; }

    public int SentToday { get; set; }
}

public class MessagingLimitSettings
{
    public int DefaultLimit { get; set; }

    public List<MessagingLimitUserRow> Users { get; set; } = [];
}

public class UpdateDefaultLimitRequest
{
    [Range(1, MessagingLimitDefaults.MaxDailyLimit,
        ErrorMessage = "The default limit must be between 1 and 500.")]
    public int DailyLimit { get; set; }
}

public class SetUserLimitRequest
{
    [Range(0, MessagingLimitDefaults.MaxDailyLimit,
        ErrorMessage = "The limit must be between 0 and 500.")]
    public int DailyLimit { get; set; }
}
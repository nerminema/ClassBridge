using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

public class NotificationPreferenceItem
{
    public NotificationType Type { get; set; }
    public bool InAppEnabled { get; set; } = true;
    public bool EmailEnabled { get; set; } = true;
}

public class SaveNotificationPreferencesRequest
{
    [Required]
    [MaxLength(20)]
    public List<NotificationPreferenceItem> Items { get; set; } = [];
}
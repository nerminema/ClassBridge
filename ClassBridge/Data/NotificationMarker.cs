using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Models;

// "This notice was already sent." The scheduled notifications look at the
// data again and again, so each one claims a unique key before it is sent
// and is never sent twice - even when the person switched the in-app
// notice off, which leaves no Notification row to look for.
[Index(nameof(Key), IsUnique = true)]
public sealed class NotificationMarker
{
    public int Id { get; set; }

    [MaxLength(200)]
    public string Key { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

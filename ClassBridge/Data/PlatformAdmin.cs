using ClassBridge.Data;

namespace ClassBridge.Models;

// Money a platform admin sent to a group's teacher.
public class GroupPayout
{
    public int Id { get; set; }

    public int GroupId { get; set; }

    public Group Group { get; set; } = null!;

    public decimal AmountEgp { get; set; }

    // Bank or wallet transfer reference.
    public string? Reference { get; set; }

    public string? Note { get; set; }

    public DateTime PaidAtUtc { get; set; } = DateTime.UtcNow;

    public string PaidByUserId { get; set; } = string.Empty;
}

// Per payment method: on/off and the provider keys (encrypted).
public class PaymentProviderSetting
{
    public int Id { get; set; }

    public string MethodId { get; set; } = string.Empty;

    public bool IsEnabled { get; set; }

    public string? MerchantIdProtected { get; set; }

    public string? ApiKeyProtected { get; set; }

    public string? SecretKeyProtected { get; set; }

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

// Platform-wide settings. A single row with Id 1.
public class PlatformSettings
{
    public int Id { get; set; }

    // Taken from every student payment (0-50%).
    public decimal PlatformFeePercent { get; set; } = 10m;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    // The AI (OpenRouter) key an admin saved, encrypted. Null means the key
    // from configuration is used.
    public string? AiApiKeyProtected { get; set; }

    public DateTime? AiApiKeyUpdatedAtUtc { get; set; }

    // An admin switched the AI assistant off for maintenance.
    public bool AiAssistantDisabled { get; set; }
}

// Every change a platform admin makes.
public class AdminAuditEntry
{
    public long Id { get; set; }

    public string ActorUserId { get; set; } = string.Empty;

    public string? ActorEmail { get; set; }

    public string Action { get; set; } = string.Empty;

    public string TargetType { get; set; } = string.Empty;

    public string? TargetId { get; set; }

    public string? Details { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

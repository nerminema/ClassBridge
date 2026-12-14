using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

public static class WithdrawalRules
{
    // The balance a referrer needs before asking to withdraw it.
    public const decimal MinimumEgp = 1000m;
}

public static class WithdrawalMethods
{
    public const string InstaPay = "instapay";
    public const string Wallet = "wallet";
    public const string Bank = "bank";

    public static string Label(string? id) => id switch
    {
        InstaPay => "InstaPay",
        Wallet => "Mobile wallet",
        Bank => "Bank account",
        _ => "Not connected"
    };
}

// Where a referrer's money is sent.
public sealed class WithdrawalInfo
{
    public string Method { get; set; } = string.Empty;
    public string HolderName { get; set; } = string.Empty;

    // Full for admins; only the last digits for the referrer.
    public string Account { get; set; } = string.Empty;
    public string? BankName { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
}

public sealed class SaveWithdrawalRequest
{
    [Required(ErrorMessage = "Choose a withdrawal method.")]
    public string Method { get; set; } = WithdrawalMethods.InstaPay;

    [Required(ErrorMessage = "Enter the account holder's name.")]
    [StringLength(150)]
    public string HolderName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter the account or number to send money to.")]
    [StringLength(100)]
    public string Account { get; set; } = string.Empty;

    [StringLength(100)]
    public string? BankName { get; set; }
}

public sealed class ReferredTeacherItem
{
    public string TeacherUserId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    // Admins only.
    public string? Email { get; set; }

    // Null once the teacher has been removed from this referrer.
    public DateTime? LinkedAtUtc { get; set; }

    public int Payments { get; set; }

    // What the teacher earned on the payments that count for this referrer.
    public decimal TeacherEarnedEgp { get; set; }
    public decimal ShareEgp { get; set; }
}

public sealed class ReferralPayoutItem
{
    public int Id { get; set; }
    public decimal AmountEgp { get; set; }
    public string Method { get; set; } = string.Empty;
    public string? Reference { get; set; }
    public string? Note { get; set; }
    public DateTime PaidAtUtc { get; set; }
}

public sealed class ReferrerSummary
{
    public string UserId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Email { get; set; }
    public bool IsDisabled { get; set; }

    // Admins only: a secret key has been generated and not used yet.
    public bool HasUnusedKey { get; set; }
    public decimal SharePercent { get; set; }
    public decimal EarnedEgp { get; set; }
    public decimal PaidOutEgp { get; set; }
    public decimal DueEgp { get; set; }

    // A withdrawal the referrer asked for that has not been sent yet.
    public decimal? RequestedEgp { get; set; }
    public DateTime? RequestedAtUtc { get; set; }
    public WithdrawalInfo? Withdrawal { get; set; }
    public List<ReferredTeacherItem> Teachers { get; set; } = [];
    public List<ReferralPayoutItem> Payouts { get; set; } = [];
}

public sealed class TeacherChoice
{
    public string UserId { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
}

public sealed class AdminReferrersResponse
{
    public List<ReferrerSummary> Referrers { get; set; } = [];

    // Teachers who have no referrer yet.
    public List<TeacherChoice> FreeTeachers { get; set; } = [];
}

public sealed class CreateReferrerRequest
{
    [Required(ErrorMessage = "Enter the full name.")]
    [StringLength(150)]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter the email address.")]
    [EmailFormat]
    [StringLength(EmailFormatAttribute.MaxLength)]
    public string Email { get; set; } = string.Empty;

    [Range(typeof(decimal), "0.01", "100", ErrorMessage = "Enter a percentage between 0.01 and 100.")]
    public decimal SharePercent { get; set; } = 20m;
}

// The secret key is shown to the admin this once.
public sealed record ReferrerKey(string UserId, string FullName, string Email, string SecretKey);

public sealed class SetReferrerShareRequest
{
    [Range(typeof(decimal), "0.01", "100", ErrorMessage = "Enter a percentage between 0.01 and 100.")]
    public decimal SharePercent { get; set; }
}

public sealed class RecordReferralPayoutRequest
{
    [Required]
    public string ReferrerUserId { get; set; } = string.Empty;

    [Range(typeof(decimal), "0.01", "10000000", ErrorMessage = "Enter an amount greater than zero.")]
    public decimal AmountEgp { get; set; }

    [StringLength(100)]
    public string? Reference { get; set; }

    [StringLength(300)]
    public string? Note { get; set; }
}

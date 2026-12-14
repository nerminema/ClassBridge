using ClassBridge.Data;

namespace ClassBridge.Models;

// A referring account: what it earns and where its money is sent.
public class ReferrerProfile
{
    public string UserId { get; set; } = string.Empty;

    public ApplicationUser User { get; set; } = null!;

    // Percent of ClassBridge's fee (not of the whole payment).
    public decimal SharePercent { get; set; }

    // Hash of the one-time secret key that lets the referrer choose a password.
    // Null once it has been used. The key itself is never stored.
    public string? SetupKeyHash { get; set; }

    // "instapay", "wallet" or "bank". Null until the referrer connects one.
    public string? WithdrawalMethod { get; set; }

    // Holder name, account and bank, encrypted.
    public string? WithdrawalDetailsProtected { get; set; }

    public DateTime? WithdrawalUpdatedAtUtc { get; set; }

    // Money the referrer has asked to withdraw and has not been sent yet.
    public decimal? WithdrawalRequestedEgp { get; set; }

    public DateTime? WithdrawalRequestedAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

// A teacher counted for a referrer. A teacher has one referrer at a time.
public class ReferredTeacher
{
    public string TeacherUserId { get; set; } = string.Empty;

    public ApplicationUser TeacherUser { get; set; } = null!;

    public string ReferrerUserId { get; set; } = string.Empty;

    public ReferrerProfile Referrer { get; set; } = null!;

    public DateTime LinkedAtUtc { get; set; } = DateTime.UtcNow;
}

// Money a platform admin sent to a referrer.
public class ReferralPayout
{
    public int Id { get; set; }

    public string ReferrerUserId { get; set; } = string.Empty;

    public ReferrerProfile Referrer { get; set; } = null!;

    public decimal AmountEgp { get; set; }

    // The method it was sent by, as it was at the time.
    public string Method { get; set; } = string.Empty;

    public string? Reference { get; set; }

    public string? Note { get; set; }

    public DateTime PaidAtUtc { get; set; } = DateTime.UtcNow;

    public string PaidByUserId { get; set; } = string.Empty;
}

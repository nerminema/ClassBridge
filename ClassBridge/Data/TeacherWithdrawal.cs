using ClassBridge.Data;

namespace ClassBridge.Models;

// Where a teacher's earnings are sent, and the withdrawal they have asked for.
// One row per teacher; the account details are encrypted.
public class TeacherWithdrawal
{
    public string UserId { get; set; } = string.Empty;

    public ApplicationUser User { get; set; } = null!;

    // "instapay", "wallet" or "bank".
    public string? Method { get; set; }

    // Holder name, account and bank or wallet provider, encrypted.
    public string? DetailsProtected { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    // Asked for and not sent yet. An admin sends it and records the payout.
    public decimal? RequestedEgp { get; set; }

    public DateTime? RequestedAtUtc { get; set; }
}

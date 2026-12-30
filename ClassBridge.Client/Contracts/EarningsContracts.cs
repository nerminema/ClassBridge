namespace ClassBridge.Client.Contracts;

public sealed class EarningsGroupOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsArchived { get; set; }
}

// One payment a student (or their parent) made to one of the teacher's groups.
public sealed class EarningsPayment
{
    public int Id { get; set; }
    public DateTime PaidAtUtc { get; set; }
    public string StudentName { get; set; } = string.Empty;
    public int GroupId { get; set; }
    public string GroupName { get; set; } = string.Empty;

    // "Join", "Renewal", "Lesson" or "Cash".
    public string Kind { get; set; } = string.Empty;

    // Cash payments only: who noted it down.
    public string? RecordedByName { get; set; }
    public decimal GrossEgp { get; set; }
    public decimal PlatformFeeEgp { get; set; }
    public decimal NetEgp { get; set; }

    // The teacher the payment counts for, shown to organizations.
    public string? TeacherUserId { get; set; }
    public string? TeacherName { get; set; }
}

public sealed class EarningsMonth
{
    public DateTime MonthStartUtc { get; set; }
    public string Label { get; set; } = string.Empty;
    public decimal NetEgp { get; set; }

    // Students who joined a selected group in this month.
    public int NewStudents { get; set; }
}

public sealed class EarningsView
{
    // The teacher's time zone, for the dates in the list.
    public string TimeZoneId { get; set; } = string.Empty;
    public List<EarningsGroupOption> Groups { get; set; } = [];
    public List<EarningsPayment> Payments { get; set; } = [];
    public int PaymentCount { get; set; }

    // Only the newest payments are listed; the totals cover all of them.
    public bool PaymentsTruncated { get; set; }
    public decimal TotalGrossEgp { get; set; }
    public decimal TotalFeeEgp { get; set; }

    // Part of the total the teacher was paid in cash, and the fees on cash
    // that online payments have not covered yet.
    public decimal TotalCashEgp { get; set; }
    public decimal CashFeeOwedEgp { get; set; }

    // What the teacher keeps: payments minus the platform fee.
    public decimal TotalNetEgp { get; set; }

    // The last twelve months up to and including this one, for the graphs.
    public List<EarningsMonth> Months { get; set; } = [];

    // False for an organization's teachers, and for managers: the money goes
    // to the organization's owner.
    public bool CanWithdraw { get; set; } = true;

    // Withdrawing. These cover all of the teacher's groups, whatever the filters say.
    public WithdrawalInfo? Withdrawal { get; set; }

    // Earned and not sent yet, in groups whose payout is open.
    public decimal AvailableEgp { get; set; }

    // Earned in groups still waiting for enough paying students.
    public decimal OnHoldEgp { get; set; }
    public decimal PaidOutEgp { get; set; }

    // A withdrawal asked for and not sent yet.
    public decimal? RequestedEgp { get; set; }
    public DateTime? RequestedAtUtc { get; set; }
}

// Wallet providers the teacher can pick; stored with the withdrawal method.
public static class WalletProviders
{
    public static readonly string[] All = ["Vodafone Cash", "Orange Cash", "Etisalat Cash", "WE Pay", "Other wallet"];
}

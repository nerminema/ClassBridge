namespace ClassBridge.Client.Contracts;

// What a parent sees and can pay for one linked child.
public sealed class FamilyPayments
{
    public decimal TotalPaidEgp { get; set; }

    // Subscriptions that have ended and must be paid to get back in.
    public decimal DueNowEgp { get; set; }

    public List<FamilySubscription> Subscriptions { get; set; } = [];

    // Paid lessons the child has not bought yet.
    public List<FamilyLesson> Lessons { get; set; } = [];

    // Newest first.
    public List<FamilyPayment> History { get; set; } = [];
}

public sealed class FamilySubscription
{
    public int GroupId { get; set; }
    public string GroupName { get; set; } = string.Empty;
    public BillingInterval BillingInterval { get; set; } = BillingInterval.Monthly;

    // What a renewal costs: 0 in a per-lesson group.
    public decimal AmountEgp { get; set; }
    public DateTime? PaidUntilUtc { get; set; }

    // The paid period ended, so the group is locked for the child.
    public bool IsLapsed { get; set; }
    public bool IsSuspended { get; set; }
    public bool CanPay { get; set; }

    // Where the paid period would end if it were paid now.
    public DateTime PaidUntilIfPaidNowUtc { get; set; }
}

public sealed class FamilyLesson
{
    public int LessonId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string GroupName { get; set; } = string.Empty;
    public decimal PriceEgp { get; set; }

    // False while the group is suspended or its subscription has ended.
    public bool CanPay { get; set; }
}

public sealed class FamilyPayment
{
    public DateTime DateUtc { get; set; }
    public string GroupName { get; set; } = string.Empty;

    // "Join", "Renewal" or "Lesson: <title>".
    public string Kind { get; set; } = string.Empty;
    public decimal AmountEgp { get; set; }

    // "Paid", "Pending" or "Failed".
    public string Status { get; set; } = string.Empty;

    // "You", the child's name, or "Another parent".
    public string PaidBy { get; set; } = string.Empty;
    public string? Reference { get; set; }
}

public sealed class FamilyPaymentResult
{
    public decimal AmountEgp { get; set; }
    public string? Reference { get; set; }
}

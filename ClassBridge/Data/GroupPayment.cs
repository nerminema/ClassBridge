using ClassBridge.Data;

namespace ClassBridge.Models;

public enum GroupPaymentKind
{
    Join = 1,
    Renewal = 2,

    // One paid lesson, bought on top of (or instead of) the group fee.
    Lesson = 3
}

public enum GroupPaymentStatus
{
    // Created before the gateway is called. One that stays Pending was
    // interrupted and needs a look.
    Pending = 1,
    Paid = 2,
    Failed = 3
}

// One attempt by a student to pay a group's joining fee or renewal.
public class GroupPayment
{
    public int Id { get; set; }

    public int GroupId { get; set; }

    public Group Group { get; set; } = null!;

    public string StudentUserId { get; set; } = string.Empty;

    public ApplicationUser StudentUser { get; set; } = null!;

    // Who paid: the student, or a parent paying for them. Null on payments
    // made before parents could pay (those were the student's own).
    public string? PaidByUserId { get; set; }

    public ApplicationUser? PaidByUser { get; set; }

    public GroupPaymentKind Kind { get; set; }

    // Lesson payments only: the lesson that was bought.
    public int? LessonId { get; set; }

    public Lesson? Lesson { get; set; }

    public GroupPaymentStatus Status { get; set; } = GroupPaymentStatus.Pending;

    // The fee at the time of payment, so later fee changes don't rewrite it.
    public decimal AmountEgp { get; set; }

    // The platform's cut, fixed when the payment is created.
    public decimal PlatformFeeEgp { get; set; }

    // The referrer of the group's teacher and their part of the platform
    // fee, both fixed when the payment is created.
    public string? ReferrerUserId { get; set; }

    public decimal ReferralShareEgp { get; set; }

    // Who the payment belongs to, when the group has since moved to another
    // teacher; null means the group's current owner.
    public string? TeacherUserId { get; set; }

    // Set when the student paid the teacher in cash: who recorded it. The
    // teacher already has the money, so only the platform fee counts against
    // what ClassBridge owes them. Null for payments made online.
    public string? CashRecordedByUserId { get; set; }

    // The payment gateway's own reference for this charge.
    public string? ProviderReference { get; set; }

    public string? FailureReason { get; set; }

    // The stretch of time this payment covers.
    public DateTime? PeriodStartUtc { get; set; }

    public DateTime? PeriodEndUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? PaidAtUtc { get; set; }
}

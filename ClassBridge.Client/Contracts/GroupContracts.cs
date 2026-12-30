using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Services;

namespace ClassBridge.Client.Contracts;

// The role a person holds inside one group. It lives on the membership,
// not on the account, so the same person can be a student in one group
// and an assistant in another.
public enum GroupRole
{
    Teacher = 1,
    Assistant = 2,
    Student = 3
}

public enum GroupMemberStatus
{
    Active = 1,
    Pending = 2,
    Banned = 3,
    Removed = 4
}

// Limits for what a teacher can charge. Kept in one place so the form,
// the validation and the database defaults agree.
public static class GroupPricing
{
    public const decimal MinFeeEgp = 200m;

    public const decimal MaxFeeEgp = 100000m;

    public const int MinRenewalDay = 1;

    // Stops at 28 so the renewal day exists in every month.
    public const int MaxRenewalDay = 28;

    public const int MaxMinStudents = 1000;

    // Students who must pay before a teacher's earnings are released.
    // Set by ClassBridge for every new group; only platform admins change it.
    public const int DefaultMinStudents = 10;
}

// The teacher's own pattern for the codes of students who join a group:
// a prefix and a running number, e.g. PHY-001, PHY-002.
public static class StudentCodeSequence
{
    public const int MaxPrefix = 10;

    public const int MaxDigits = 6;

    public const string PrefixPattern = "^[A-Za-z0-9-]*$";

    public static string Format(string? prefix, string start, long number) =>
        (prefix?.Trim().ToUpperInvariant() ?? string.Empty) +
        number.ToString(System.Globalization.CultureInfo.InvariantCulture)
            .PadLeft(start.Length, '0');

    // The number in a code that belongs to this prefix, or null.
    public static long? NumberOf(string code, string prefix)
    {
        if (!code.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var rest = code.AsSpan(prefix.Length);

        return rest.Length is > 0 and <= 15 && long.TryParse(
            rest, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var number)
            ? number
            : null;
    }

    public static bool IsStart(string? start) =>
        start?.Trim() is { Length: > 0 and <= MaxDigits } digits &&
        digits.All(char.IsAsciiDigit);
}

// One card on "My groups".
public sealed class GroupCard
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public int? SubjectId { get; set; }

    public string? SubjectName { get; set; }

    public int? TermId { get; set; }

    public string? TermName { get; set; }

    public GroupRole Role { get; set; }

    public int MemberCount { get; set; }

    public bool IsArchived { get; set; }

    public bool IsSuspended { get; set; }

    public decimal FeeEgp { get; set; }

    public BillingInterval BillingInterval { get; set; } = BillingInterval.Monthly;

    // The group's next renewal day (end of the current billing cycle).
    public DateTime NextRenewalUtc { get; set; }

    // Students only: the viewer's own subscription.
    public DateTime? PaidUntilUtc { get; set; }

    // Students only: the paid period ended, so the group is locked.
    public bool SubscriptionExpired { get; set; }

    public bool CanRenew { get; set; }

    // Staff only: active students, and how many are paid up right now.
    public int ActiveStudents { get; set; }

    public int PaidUpStudents { get; set; }

    // The owner only, for an open group: the link students join with.
    public string? JoinPath { get; set; }
}

// Group settings → "Copy materials to a new group": a new group with the same
// subject and price, and copies of the lessons and their files. Quizzes,
// homework, sessions, members and dates stay behind.
public sealed class CopyGroupRequest
{
    [Required(ErrorMessage = "Group name is required.")]
    [StringLength(100, ErrorMessage = "Group name cannot exceed 100 characters.")]
    public string Name { get; set; } = string.Empty;

    // Optional: the term the new group is for.
    public int? TermId { get; set; }
}

// How students pay for a group. Recurring plans renew on the group's
// renewal day; one-time and per-lesson plans never lapse.
public enum BillingInterval
{
    Weekly = 1,
    Monthly = 2,
    Quarterly = 3,
    Yearly = 4,

    // Pay once, keep access for good.
    OneTime = 5,

    // Joining is free; each lesson is bought on its own.
    PerLesson = 6
}

// The billing rules shared by the server and the pages.
public static class BillingCycle
{
    // Under this many days left, renewal reminders and the amber bar kick in
    // (one day for weekly groups).
    public const int ReminderDays = 3;

    // A subscription can be renewed this many days before the paid period ends.
    public const int RenewalWindowDays = 7;

    // The paid-until date of plans that never lapse.
    public static readonly DateTime Forever =
        new(9999, 12, 31, 0, 0, 0, DateTimeKind.Utc);

    public static bool IsForever(DateTime? paidUntilUtc) =>
        paidUntilUtc?.Year >= 9999;

    public static bool IsRecurring(BillingInterval interval) =>
        interval is BillingInterval.Weekly or BillingInterval.Monthly
            or BillingInterval.Quarterly or BillingInterval.Yearly;

    public static int ReminderDaysFor(BillingInterval interval) =>
        interval == BillingInterval.Weekly ? 1 : ReminderDays;

    // Weekly groups renew on a weekday (1 = Monday ... 7 = Sunday), the
    // others on a day of the month (1-28).
    public static int MaxRenewalDay(BillingInterval interval) =>
        interval == BillingInterval.Weekly ? 7 : GroupPricing.MaxRenewalDay;

    // The end of the paid period for a payment made at fromUtc: the next
    // renewal day (00:00 in Cairo, returned as UTC), plus the extra months of
    // longer plans.
    public static DateTime PeriodEndAfter(
        BillingInterval interval,
        int renewalDay,
        DateTime fromUtc)
    {
        if (!IsRecurring(interval))
        {
            return Forever;
        }

        // Work on the Cairo calendar and convert only the result: the UTC date
        // is still the day before during the first hours of a Cairo day.
        var from = WorkspaceTime.ToLocal(fromUtc);

        if (interval == BillingInterval.Weekly)
        {
            var weekday = Math.Clamp(renewalDay, 1, 7) % 7; // 7 -> Sunday (0)
            var ahead = (weekday - (int)from.DayOfWeek + 7) % 7;
            var candidate = from.Date.AddDays(ahead);
            return WorkspaceTime.ToUtc(candidate > from ? candidate : candidate.AddDays(7));
        }

        var day = Math.Clamp(renewalDay, GroupPricing.MinRenewalDay, GroupPricing.MaxRenewalDay);
        var next = new DateTime(from.Year, from.Month, day);

        if (next <= from)
        {
            next = next.AddMonths(1);
        }

        return WorkspaceTime.ToUtc(next.AddMonths(MonthsIn(interval) - 1));
    }

    // The start of the cycle that ends at cycleEndUtc.
    public static DateTime StartOf(BillingInterval interval, DateTime cycleEndUtc)
    {
        var end = WorkspaceTime.ToLocal(cycleEndUtc);

        return WorkspaceTime.ToUtc(interval == BillingInterval.Weekly
            ? end.AddDays(-7)
            : end.AddMonths(-MonthsIn(interval)));
    }

    public static DateTime StartOf(DateTime cycleEndUtc) =>
        StartOf(BillingInterval.Monthly, cycleEndUtc);

    private static int MonthsIn(BillingInterval interval) => interval switch
    {
        BillingInterval.Quarterly => 3,
        BillingInterval.Yearly => 12,
        _ => 1
    };

    public static string Name(BillingInterval interval) => interval switch
    {
        BillingInterval.Weekly => "Weekly",
        BillingInterval.Monthly => "Monthly",
        BillingInterval.Quarterly => "Every 3 months",
        BillingInterval.Yearly => "Yearly",
        BillingInterval.OneTime => "One-time payment",
        BillingInterval.PerLesson => "Per lesson",
        _ => interval.ToString()
    };

    // "200 EGP / month", "1500 EGP once", "50 EGP per lesson".
    public static string PriceText(BillingInterval interval, decimal feeEgp) =>
        $"{feeEgp:0.##} EGP " + interval switch
        {
            BillingInterval.Weekly => "/ week",
            BillingInterval.Monthly => "/ month",
            BillingInterval.Quarterly => "/ 3 months",
            BillingInterval.Yearly => "/ year",
            BillingInterval.OneTime => "once",
            BillingInterval.PerLesson => "per lesson",
            _ => ""
        };

    public static string FeeLabel(BillingInterval interval) => interval switch
    {
        BillingInterval.Weekly => "Weekly fee (EGP)",
        BillingInterval.Monthly => "Monthly fee (EGP)",
        BillingInterval.Quarterly => "Fee every 3 months (EGP)",
        BillingInterval.Yearly => "Yearly fee (EGP)",
        BillingInterval.OneTime => "One-time fee (EGP)",
        BillingInterval.PerLesson => "Price per lesson (EGP)",
        _ => "Fee (EGP)"
    };

    public static string WeekdayName(int day) =>
        ((DayOfWeek)(Math.Clamp(day, 1, 7) % 7)).ToString();

    // The plans in the order the form lists them.
    public static readonly BillingInterval[] All =
    [
        BillingInterval.Monthly,
        BillingInterval.Weekly,
        BillingInterval.Quarterly,
        BillingInterval.Yearly,
        BillingInterval.OneTime,
        BillingInterval.PerLesson
    ];
}

// What a lesson costs a student on top of the group fee.
public static class LessonPricing
{
    public const decimal MinPriceEgp = 20m;

    public const decimal MaxPriceEgp = 100000m;

    // lessonPrice: null = the group's default, 0 = free, > 0 = its own price.
    // In a per-lesson group the default is the group's lesson price; in
    // other groups lessons are included in the fee.
    public static decimal EffectivePrice(
        decimal? lessonPrice,
        BillingInterval interval,
        decimal groupFeeEgp) =>
        lessonPrice ?? (interval == BillingInterval.PerLesson ? groupFeeEgp : 0m);
}

// A group for pickers (lessons, sessions, homework, quizzes...).
public sealed class GroupOption
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    // Filled for the teacher's pickers, so the lesson form can explain prices.
    public BillingInterval BillingInterval { get; set; } = BillingInterval.Monthly;

    public decimal FeeEgp { get; set; }
}

public sealed class GroupDetails
{
    public bool ManageStudents { get; set; }
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public int? SubjectId { get; set; }

    public string? SubjectName { get; set; }

    public int? TermId { get; set; }

    public string? TermName { get; set; }

    // Staff only: the group's active assistants.
    public List<string> AssistantUserIds { get; set; } = [];

    public bool IsArchived { get; set; }

    // Suspended by a ClassBridge admin: no payments, students locked out.
    public bool IsSuspended { get; set; }

    public string? SuspensionReason { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public int MemberCount { get; set; }

    // The viewer's own role in the group.
    public GroupRole MyRole { get; set; }

    // True for the teacher who owns the group: settings and editing.
    public bool IsOwner { get; set; }

    public bool IsStaff =>
        MyRole is GroupRole.Teacher or GroupRole.Assistant;

    public decimal JoinFeeEgp { get; set; }

    public BillingInterval BillingInterval { get; set; } = BillingInterval.Monthly;

    public bool IsRecurring => BillingCycle.IsRecurring(BillingInterval);

    public int RenewalDay { get; set; }

    public int MinStudentsForPayout { get; set; }

    // Owner only: the student code sequence. No start = random codes.
    public string? CodePrefix { get; set; }

    public string? CodeStart { get; set; }

    // The next renewal day, counted from now.
    public DateTime NextRenewalUtc { get; set; }

    // Owner only: the path of the group link, e.g. /join/3f9a...
    public string? JoinPath { get; set; }

    // Students only: the viewer's own subscription.
    public DateTime? PaidUntilUtc { get; set; }

    // The paid period has ended: the classroom stays closed until renewed.
    public bool SubscriptionExpired { get; set; }

    // Renewal opens a week before the paid period ends.
    public bool CanRenew { get; set; }

    // Staff only: active students, and how many are paid up right now.
    public int ActiveStudents { get; set; }

    public int PaidUpStudents { get; set; }
}

public sealed class SaveGroupRequest : IValidatableObject
{
    [Required(ErrorMessage = "Group name is required.")]
    [StringLength(100, ErrorMessage = "Group name cannot exceed 100 characters.")]
    public string Name { get; set; } = string.Empty;

    [StringLength(500, ErrorMessage = "Description cannot exceed 500 characters.")]
    public string? Description { get; set; }

    // Optional: one of the workspace's subjects and terms.
    public int? SubjectId { get; set; }

    public int? TermId { get; set; }

    // The assistants the group should have. Null leaves them as they are
    // (older clients); a list adds the missing ones and removes the rest.
    public List<string>? AssistantUserIds { get; set; }

    public BillingInterval BillingInterval { get; set; } = BillingInterval.Monthly;

    // The fee for one billing period, the one-time fee, or the price of
    // one lesson in a per-lesson group. Checked in Validate below.
    public decimal JoinFeeEgp { get; set; } = GroupPricing.MinFeeEgp;

    // Day of the month (1-28), or weekday (1-7) for weekly groups.
    // Ignored for one-time and per-lesson groups.
    [Range(1, 28, ErrorMessage = "Choose a renewal day between 1 and 28.")]
    public int RenewalDay { get; set; } = 1;

    // Codes for students who join through the link: random, or the teacher's
    // own sequence (prefix, then a number counting up from CodeStart).
    public bool UseCodeSequence { get; set; }

    public string? CodePrefix { get; set; }

    public string? CodeStart { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (UseCodeSequence)
        {
            var prefix = CodePrefix?.Trim() ?? string.Empty;

            if (prefix.Length > StudentCodeSequence.MaxPrefix ||
                !System.Text.RegularExpressions.Regex.IsMatch(prefix, StudentCodeSequence.PrefixPattern))
            {
                yield return new ValidationResult(
                    "The code letters can be up to 10 English letters, numbers or dashes.",
                    [nameof(CodePrefix)]);
            }

            if (!StudentCodeSequence.IsStart(CodeStart))
            {
                yield return new ValidationResult(
                    "Write the first code number, up to 6 digits.",
                    [nameof(CodeStart)]);
            }
        }

        if (!Enum.IsDefined(BillingInterval))
        {
            yield return new ValidationResult(
                "Choose a payment plan.",
                [nameof(BillingInterval)]);
            yield break;
        }

        var min = BillingInterval == BillingInterval.PerLesson
            ? LessonPricing.MinPriceEgp
            : GroupPricing.MinFeeEgp;

        if (JoinFeeEgp < min || JoinFeeEgp > GroupPricing.MaxFeeEgp)
        {
            yield return new ValidationResult(
                $"The fee must be between {min:0} and {GroupPricing.MaxFeeEgp:#,0} EGP.",
                [nameof(JoinFeeEgp)]);
        }

        if (BillingInterval == BillingInterval.Weekly && RenewalDay > 7)
        {
            yield return new ValidationResult(
                "Choose the weekday when the weekly fee renews.",
                [nameof(RenewalDay)]);
        }
    }

    // Ignored by the server: teachers cannot choose it. Kept so older
    // clients still send a valid request.
    [Range(1, 1000,
        ErrorMessage = "The minimum number of students must be between 1 and 1000.")]
    public int MinStudentsForPayout { get; set; } = GroupPricing.DefaultMinStudents;
}

// What a student sees when they open a group link.
public enum GroupJoinState
{
    // Not a member yet: can pay and join.
    CanJoin = 1,

    // Already a member with a paid subscription.
    AlreadyMember = 2,

    // A member whose paid period ended or is about to end.
    NeedsRenewal = 3,

    Banned = 4,

    // The group is archived.
    Closed = 5,

    // Teachers, assistants and parents cannot join with a link.
    NotAStudent = 6
}

public sealed class GroupJoinInfo
{
    public int GroupId { get; set; }

    public string GroupName { get; set; } = string.Empty;

    public string? Description { get; set; }

    public string TeacherName { get; set; } = string.Empty;

    public decimal FeeEgp { get; set; }

    public BillingInterval BillingInterval { get; set; } = BillingInterval.Monthly;

    public int RenewalDay { get; set; }

    // Where the paid period would end if the student paid now.
    public DateTime PaidUntilIfPaidNowUtc { get; set; }

    public GroupJoinState State { get; set; }
}

public sealed class GroupJoinResult
{
    public int GroupId { get; set; }

    public decimal AmountEgp { get; set; }

    public DateTime PaidUntilUtc { get; set; }

    public string? Reference { get; set; }
}

// The teacher's money for one group.
public sealed class GroupEarnings
{
    public decimal TotalCollectedEgp { get; set; }

    // ClassBridge's share of the payments.
    public decimal PlatformFeesEgp { get; set; }

    // Already transferred to the teacher by ClassBridge.
    public decimal PaidOutEgp { get; set; }

    // Students whose current paid period is covered by a payment.
    public int PayingStudents { get; set; }

    public int MinStudentsForPayout { get; set; }

    // True once the minimum was reached; it stays true after that.
    public bool PayoutUnlocked { get; set; }

    public decimal AvailableEgp { get; set; }

    public decimal HeldEgp { get; set; }

    // Part of the total the teacher was paid in cash.
    public decimal CashEgp { get; set; }

    public int PaymentCount { get; set; }

    // An organization's teacher: the organization receives the money, so
    // only what their students paid is shown.
    public bool ForOrganization { get; set; }
}

public sealed class GroupMemberItem
{
    public string UserId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? Email { get; set; }

    public GroupRole Role { get; set; }

    public GroupMemberStatus Status { get; set; }

    public DateTime JoinedAtUtc { get; set; }

    // Staff only, students only: paid up to this moment (null = never paid).
    public DateTime? PaidUntilUtc { get; set; }

    // Filled for the viewer: which actions the buttons may offer.
    public bool CanManage { get; set; }

    // "Paid in cash" is offered, and until when such a payment would cover.
    public bool CanRecordCash { get; set; }
    public DateTime? CashCoversUntilUtc { get; set; }

    // The newest cash payment, so the teacher can take back a wrong entry.
    public decimal? LastCashEgp { get; set; }
}

public static class CashRules
{
    public const decimal MaxAmountEgp = 100_000m;
}

public sealed class CashPaymentRequest
{
    public decimal AmountEgp { get; set; }
}

// Workspace students with a login who are not active in the group yet.
public sealed class GroupCandidate
{
    public string UserId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? StudentCode { get; set; }
}

public sealed class AddGroupMemberRequest
{
    // Pick a student from the candidates list...
    public string? UserId { get; set; }

    // ...or type the email of an existing account.
    [EmailFormat]
    [StringLength(EmailFormatAttribute.MaxLength)]
    public string? Email { get; set; }

    public GroupRole Role { get; set; } = GroupRole.Student;
}

public enum GroupMemberAction
{
    MakeAssistant = 1,
    RemoveAssistant = 2,
    Remove = 3,
    Ban = 4,
    Unban = 5
}

// G3 Classroom: everything that belongs to the group.
public sealed class ClassroomResponse
{
    public List<ClassroomLesson> Lessons { get; set; } = [];

    public List<ClassroomSession> UpcomingSessions { get; set; } = [];

    public List<ClassroomAssignment> Assignments { get; set; } = [];

    public List<ClassroomQuiz> Quizzes { get; set; } = [];

    public List<ClassroomAnnouncement> Announcements { get; set; } = [];
}

public sealed class ClassroomLesson
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? Summary { get; set; }

    public int MaterialCount { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    // What a student pays for this lesson on top of the group fee (0 = included).
    public decimal PriceEgp { get; set; }

    // Students: they bought it (or it is free / included).
    public bool IsUnlocked { get; set; } = true;

    // Staff: how many students bought it.
    public int BuyerCount { get; set; }
}

// The result of buying one paid lesson.
public sealed class LessonPurchaseResult
{
    public int LessonId { get; set; }

    public decimal AmountEgp { get; set; }

    public string? Reference { get; set; }
}

public sealed class ClassroomSession
{
    public string ZoneId { get; set; } = "Africa/Cairo";
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public DateTime StartsAtUtc { get; set; }

    public DateTime EndsAtUtc { get; set; }

    public string? Location { get; set; }

    public bool IsCancelled { get; set; }
}

public sealed class ClassroomAssignment
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public DateTime DueAtUtc { get; set; }

    public decimal MaxScore { get; set; }

    public bool IsPublished { get; set; }
}

public sealed class ClassroomQuiz
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public DateTime AvailableFromUtc { get; set; }

    public DateTime AvailableUntilUtc { get; set; }

    public bool IsPublished { get; set; }
}

// Moves a student to another group of the same workspace. Their paid
// period comes with them, so they do not pay twice.
public sealed class TransferMemberRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Choose the group to move the student to.")]
    public int TargetGroupId { get; set; }
}

// What the Publish results button did.
public sealed class PublishQuizResultsResult
{
    // Graded attempts that became visible to students just now.
    public int Published { get; set; }

    // Attempts that are not graded yet (still being taken or marked).
    public int Waiting { get; set; }
}

public sealed class ClassroomAnnouncement
{
    public int Id { get; set; }

    // Unique in the feed: teachers' and organizations' announcements are
    // numbered separately.
    public string Key { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    // Set for an announcement of the teacher's organization.
    public string? Organization { get; set; }

    // False when it was sent to all groups rather than this one.
    public bool IsForThisGroup { get; set; }

    public DateTime? PublishedAtUtc { get; set; }
}

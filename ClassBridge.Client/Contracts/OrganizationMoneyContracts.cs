using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

// The organization's money and the payslips it sends its teachers.

public sealed record OrganizationMoneyTeacher(
    string UserId,
    string Name,
    bool IsActive,
    int Payments,
    decimal GrossEgp,
    decimal FeeEgp,
    decimal NetEgp);

public sealed class OrganizationEarningsView
{
    // Totals, payments, graphs and, for the owner, withdrawing.
    public EarningsView Money { get; set; } = new();

    // Each teacher's share of the payments in the chosen dates.
    public List<OrganizationMoneyTeacher> Teachers { get; set; } = [];

    // Everyone the filter can choose, whoever is chosen now.
    public List<PayslipTeacherOption> Options { get; set; } = [];
}

public sealed record PayslipLineItem(int GroupId, string GroupName, decimal NetEgp);

// How the amount was worked out is left empty for a teacher who may not
// see their groups' earnings.
public sealed record PayslipItem(
    int Id,
    string TeacherUserId,
    string TeacherName,
    DateOnly PeriodFrom,
    DateOnly PeriodTo,
    PayslipMethod? Method,
    decimal? Percent,
    decimal? BaseNetEgp,
    decimal AmountEgp,
    string? Note,
    DateTime SentAtUtc,
    DateTime? PaidAtUtc,
    DateTime? CancelledAtUtc,
    List<PayslipLineItem> Lines);

public sealed record PayslipTeacherOption(string UserId, string Name, bool IsActive);

public sealed record OrganizationPayslips(
    // Today where the organization is, the last day a payslip can cover.
    DateOnly Today,
    List<PayslipTeacherOption> Teachers,
    List<PayslipItem> Payslips);

public sealed record PayslipPreview(
    decimal BaseNetEgp,
    int Payments,
    List<PayslipLineItem> Lines,
    // Payslips already sent for some of the same days.
    List<PayslipItem> Overlapping);

public sealed record TeacherPayslips(
    string OrganizationName,
    bool ShowsWorking,
    List<PayslipItem> Payslips);

public sealed class NewPayslip
{
    [Required(ErrorMessage = "Choose a teacher.")]
    public string TeacherUserId { get; set; } = "";

    public DateOnly From { get; set; }

    public DateOnly To { get; set; }

    public PayslipMethod Method { get; set; } = PayslipMethod.Percent;

    // For a percentage of the groups' earnings.
    public decimal? Percent { get; set; }

    // For an amount typed by hand.
    public decimal? AmountEgp { get; set; }

    [StringLength(500, ErrorMessage = "The note cannot exceed 500 characters.")]
    public string? Note { get; set; }

    // Set after confirming that some days were already on another payslip.
    public bool AllowOverlap { get; set; }
}

public static class PayslipRules
{
    public const decimal MinPercent = 0.01m;
    public const decimal MaxPercent = 100m;
    public const decimal MinAmountEgp = 0.01m;
    public const decimal MaxAmountEgp = 10_000_000m;

    public static decimal Share(decimal baseNet, decimal percent) =>
        Math.Round(baseNet * percent / 100m, 2, MidpointRounding.AwayFromZero);
}

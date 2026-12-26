using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

// Seeing money and sending payslips needs the money permission; only the
// owner sets up and asks for withdrawals.
public interface IOrganizationMoneyGateway
{
    // No teacher means all of them; no groups means all their groups.
    Task<OrganizationEarningsView> GetEarningsAsync(
        string? teacherUserId, IReadOnlyCollection<int> groupIds, DateOnly? from, DateOnly? to);

    Task<AdminActionResult> SaveWithdrawalAsync(SaveWithdrawalRequest request);

    Task<AdminActionResult> RequestWithdrawalAsync();

    Task<OrganizationPayslips> GetPayslipsAsync();

    Task<PayslipPreview> PreviewPayslipAsync(string teacherUserId, DateOnly from, DateOnly to);

    Task<int> SendPayslipAsync(NewPayslip request);

    Task SetPayslipPaidAsync(int payslipId, bool paid);

    Task CancelPayslipAsync(int payslipId);

    // For the organization's teachers: the payslips sent to them.
    Task<TeacherPayslips> GetMyPayslipsAsync();
}

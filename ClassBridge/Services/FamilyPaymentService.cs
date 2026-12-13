using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Services;

// A parent paying for a linked child. The money rules and the link check
// live in GroupJoinService; this turns the outcome into the parent pages'
// result and error types, the same way for the API and server rendering.
public sealed class FamilyPaymentService(GroupJoinService groups)
{
    public Task<FamilyPaymentResult> PayGroupAsync(ClaimsPrincipal user, int profileId, int groupId) =>
        RunAsync(async () => await groups.RenewForChildAsync(user, profileId, groupId) is { } paid
            ? new FamilyPaymentResult { AmountEgp = paid.AmountEgp, Reference = paid.Reference }
            : null);

    public Task<FamilyPaymentResult> PayLessonAsync(ClaimsPrincipal user, int profileId, int lessonId) =>
        RunAsync(async () => await groups.BuyLessonForChildAsync(user, profileId, lessonId) is { } paid
            ? new FamilyPaymentResult { AmountEgp = paid.AmountEgp, Reference = paid.Reference }
            : null);

    private static async Task<FamilyPaymentResult> RunAsync(Func<Task<FamilyPaymentResult?>> pay)
    {
        try
        {
            return await pay() ?? throw new ParentOperationException(404,
                "This payment is no longer available. Refresh the page and try again.");
        }
        catch (ValidationException exception)
        {
            throw new ParentOperationException(400, exception.Message);
        }
        catch (UnauthorizedAccessException)
        {
            throw new ParentOperationException(401, "Your session has expired. Please sign in again.");
        }
    }
}

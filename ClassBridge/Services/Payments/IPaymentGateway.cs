namespace ClassBridge.Services.Payments;

// What one charge asks the payment provider for.
public sealed record PaymentRequest(
    int PaymentId,
    string UserId,
    decimal Amount,
    string Currency,
    string Description);

public sealed record PaymentOutcome(
    bool Succeeded,
    string? Reference,
    string? Error);

// The seam between ClassBridge and a payment provider (Paymob, Kashier,
// ...). A real provider implements this and is registered in Program.cs
// instead of FakePaymentGateway.
public interface IPaymentGateway
{
    Task<PaymentOutcome> ChargeAsync(
        PaymentRequest request,
        CancellationToken cancellationToken = default);
}

namespace ClassBridge.Services.Payments;

// Pretends every charge succeeds, so the join and renewal flow can be
// built and tried before a real provider is connected. It refuses to run
// outside Development: a production site must never "take" payments that
// never happened.
public sealed class FakePaymentGateway : IPaymentGateway
{
    private readonly IHostEnvironment _environment;

    public FakePaymentGateway(IHostEnvironment environment)
    {
        _environment = environment;
    }

    public Task<PaymentOutcome> ChargeAsync(
        PaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!_environment.IsDevelopment())
        {
            throw new InvalidOperationException(
                "The fake payment gateway only runs in Development. " +
                "Register a real IPaymentGateway for other environments.");
        }

        return Task.FromResult(new PaymentOutcome(
            Succeeded: true,
            Reference: $"FAKE-{Guid.NewGuid():N}",
            Error: null));
    }
}

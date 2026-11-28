namespace OsitoPolar.IAM.Service.Application.Internal.OutboundServices;

/// <summary>What the payment provider says about a registration checkout session.</summary>
public record RegistrationSession(bool Paid, string PaymentType, int PlanId, string UserType);

/// <summary>Looks up a paid registration checkout session (Stripe in production, a fake in tests).</summary>
public interface IRegistrationSessionVerifier
{
    /// <summary>Null when the session does not exist or cannot be read.</summary>
    Task<RegistrationSession?> GetAsync(string sessionId, CancellationToken ct = default);
}

public class StripeRegistrationSessionVerifier(IConfiguration configuration, ILogger<StripeRegistrationSessionVerifier> logger) : IRegistrationSessionVerifier
{
    public async Task<RegistrationSession?> GetAsync(string sessionId, CancellationToken ct = default)
    {
        try
        {
            var client = new Stripe.StripeClient(configuration["Stripe:SecretKey"]);
            var session = await new Stripe.Checkout.SessionService(client).GetAsync(sessionId, cancellationToken: ct);
            if (session == null) return null;
            var meta = session.Metadata ?? new Dictionary<string, string>();
            if (!meta.TryGetValue("planId", out var plan) || !int.TryParse(plan, out var planId)) planId = 0;
            return new RegistrationSession(
                string.Equals(session.PaymentStatus, "paid", StringComparison.OrdinalIgnoreCase),
                meta.GetValueOrDefault("paymentType", ""),
                planId,
                meta.GetValueOrDefault("userType", ""));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[Registration] Could not read checkout session");
            return null;
        }
    }
}

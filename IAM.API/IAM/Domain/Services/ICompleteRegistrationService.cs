using OsitoPolar.IAM.Service.Interfaces.REST.Resources;

namespace OsitoPolar.IAM.Service.Domain.Services;

/// <summary>Outcome of complete-registration: an HTTP status plus the JSON body to return.</summary>
public record CompleteRegistrationResult(int StatusCode, object Body);

/// <summary>Step 2 of the paid registration: turns a paid Stripe session into an account and a profile. Idempotent per session id.</summary>
public interface ICompleteRegistrationService
{
    Task<CompleteRegistrationResult> CompleteAsync(CompleteRegistrationResource request, CancellationToken ct = default);
}

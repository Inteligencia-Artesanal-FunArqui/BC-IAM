namespace OsitoPolar.IAM.Service.Domain.Model.Commands;

/**
 * <summary>
 *     The sign up command
 * </summary>
 * <remarks>
 *     Username and password to sign up. Paid registration also passes the Stripe session that paid for the account
 *     (stored so replays are idempotent) and the account type announced in the UserRegistered event.
 * </remarks>
 */
public record SignUpCommand(string Username, string Password, string? RegistrationSessionId = null, string Role = "Owner");

using System.Security.Cryptography;
using OsitoPolar.IAM.Service.Application.Internal.OutboundServices;
using OsitoPolar.IAM.Service.Domain.Model.Aggregates;
using OsitoPolar.IAM.Service.Domain.Model.Commands;
using OsitoPolar.IAM.Service.Domain.Repositories;
using OsitoPolar.IAM.Service.Domain.Services;
using OsitoPolar.IAM.Service.Infrastructure.External.Http;
using OsitoPolar.IAM.Service.Interfaces.REST.Resources;

namespace OsitoPolar.IAM.Service.Application.Internal.CommandServices;

/// <summary>
/// Paid registration, step 2. The Stripe session id is the idempotency key: the account stores it (unique), so repeating the
/// call with the same session never creates a second account; it re-checks that the profile exists and answers the same
/// success (without a password: a generated one is only ever shown once). No e-mail is sent; the new user gets an in-app
/// welcome notification from the UserRegistered event. No token is issued: the client signs in with the chosen credentials.
/// </summary>
public class CompleteRegistrationService(
    IRegistrationSessionVerifier sessions,
    IUserCommandService users,
    IUserRepository userRepository,
    IProfilesHttpFacade profiles,
    ISubscriptionsHttpFacade subscriptions,
    ILogger<CompleteRegistrationService> logger) : ICompleteRegistrationService
{
    public const int MinPasswordLength = 8;

    public async Task<CompleteRegistrationResult> CompleteAsync(CompleteRegistrationResource r, CancellationToken ct = default)
    {
        var sessionId = (r.SessionId ?? "").Trim();
        if (sessionId.Length == 0) return Fail(400, "Invalid session ID");

        var session = await sessions.GetAsync(sessionId, ct);
        if (session == null) return Fail(400, "Invalid session ID");
        if (!session.Paid) return Fail(400, "Payment not completed. Please complete payment first.");
        if (session.PaymentType != "registration") return Fail(400, "Invalid session type");
        if (session.UserType != "Owner" && session.UserType != "Provider") return Fail(400, "Invalid session type");

        var already = await userRepository.FindByRegistrationSessionAsync(sessionId);
        if (already != null) return await ReplayAsync(already, r, session);

        var username = string.IsNullOrWhiteSpace(r.Username) ? (r.Email ?? "").Trim() : r.Username.Trim();
        if (username.Length == 0 || string.IsNullOrWhiteSpace(r.Email)) return Fail(400, "Username and email are required");
        if (string.IsNullOrWhiteSpace(r.FirstName) || string.IsNullOrWhiteSpace(r.LastName)) return Fail(400, "First and last name are required");
        if (session.UserType == "Provider" && string.IsNullOrWhiteSpace(r.CompanyName)) return Fail(400, "Company name is required for providers");

        string password;
        var generated = false;
        if (string.IsNullOrEmpty(r.Password)) { password = GenerateSecurePassword(); generated = true; }
        else if (!IsAcceptablePassword(r.Password)) return Fail(400, $"Password must have at least {MinPasswordLength} characters, a letter and a digit");
        else password = r.Password;

        if (userRepository.ExistsByUsername(username)) return Fail(400, "Username already exists");

        var plan = await subscriptions.GetSubscriptionDataById(session.PlanId);
        if (!plan.HasValue) return Fail(400, "Invalid plan ID from session");

        try
        {
            await users.Handle(new SignUpCommand(username, password, sessionId, session.UserType));
        }
        catch (Exception ex)
        {
            // Two concurrent calls with the same session: the unique index lets one win; the other answers the replay.
            var winner = await userRepository.FindByRegistrationSessionAsync(sessionId);
            if (winner != null) return await ReplayAsync(winner, r, session);
            logger.LogError(ex, "[Registration] Could not create the account for a paid session");
            return Fail(400, "Registration failed");
        }

        var user = await userRepository.FindByRegistrationSessionAsync(sessionId) ?? await userRepository.FindByUsernameAsync(username);
        if (user == null) return Fail(400, "Registration failed");

        var profileOk = await EnsureProfileAsync(user, r, session);
        if (!profileOk)
            return new CompleteRegistrationResult(503, new { message = "The profile service is not available. Repeat the request with the same sessionId; the account is already created." });

        return new CompleteRegistrationResult(200, Success(user, r, session, generated ? password : null, replayed: false));
    }

    private async Task<CompleteRegistrationResult> ReplayAsync(User user, CompleteRegistrationResource r, RegistrationSession session)
    {
        logger.LogInformation("[Registration] Session already completed for user {UserId}; replaying", user.Id);
        if (!await EnsureProfileAsync(user, r, session))
            return new CompleteRegistrationResult(503, new { message = "The profile service is not available. Repeat the request with the same sessionId; the account is already created." });
        return new CompleteRegistrationResult(200, Success(user, r, session, null, replayed: true));
    }

    /// <summary>Creates the profile (409 = it exists already = fine). False only when Profiles could not be reached or refused.</summary>
    private async Task<bool> EnsureProfileAsync(User user, CompleteRegistrationResource r, RegistrationSession session)
    {
        var limits = await subscriptions.GetSubscriptionLimits(session.PlanId);
        var maxUnits = limits?.maxEquipment ?? 10;
        var maxClients = limits?.maxClients ?? 50;
        var id = session.UserType == "Owner"
            ? await profiles.CreateOwnerProfile(user.Id, r.FirstName, r.LastName, r.Email, r.Street, r.Number, r.City, r.PostalCode, r.Country, session.PlanId, maxUnits)
            : await profiles.CreateProviderProfile(user.Id, r.CompanyName ?? "Company", r.FirstName, r.LastName, r.Email, r.Street, r.Number, r.City, r.PostalCode, r.Country, session.PlanId, maxClients, r.TaxId ?? "");
        return id != 0;
    }

    private static object Success(User user, CompleteRegistrationResource r, RegistrationSession session, string? generatedPassword, bool replayed)
    {
        var body = new Dictionary<string, object?>
        {
            ["success"] = true,
            ["message"] = "Registration completed successfully",
            ["userId"] = user.Id,
            ["username"] = user.Username,
            ["userType"] = session.UserType,
            ["email"] = r.Email,
            ["replayed"] = replayed
        };
        if (generatedPassword != null) body["generatedPassword"] = generatedPassword;
        return body;
    }

    private static CompleteRegistrationResult Fail(int status, string message) => new(status, new { message });

    public static bool IsAcceptablePassword(string p) =>
        p.Length >= MinPasswordLength && p.Any(char.IsLetter) && p.Any(char.IsDigit);

    private static string GenerateSecurePassword()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%^&*";
        var bytes = RandomNumberGenerator.GetBytes(16);
        var pw = new char[16];
        for (var i = 0; i < pw.Length; i++) pw[i] = chars[bytes[i] % chars.Length];
        pw[0] = 'A'; pw[1] = 'a'; pw[2] = '7'; // guarantee letter + digit
        return new string(pw.OrderBy(_ => RandomNumberGenerator.GetInt32(1 << 20)).ToArray());
    }
}

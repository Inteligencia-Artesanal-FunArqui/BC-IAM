using System.Text.Json.Serialization;

namespace OsitoPolar.IAM.Service.Domain.Model.Aggregates;

/**
 * <summary>
 *     The user aggregate
 * </summary>
 * <remarks>
 *     This class is used to represent a user
 * </remarks>
 */
public partial class User(string username, string passwordHash)
{
    public User() : this(string.Empty, string.Empty)
    {
    }

    public int Id { get; }
    public string Username { get; private set; } = username;

    [JsonIgnore] public string PasswordHash { get; private set; } = passwordHash;

    // Two-Factor Authentication fields
    [JsonIgnore] public string? TwoFactorSecret { get; private set; }
    public bool TwoFactorEnabled { get; private set; }
    /// <summary>True from the first sign-in until the user confirms a code: the account cannot log in without finishing 2FA setup.</summary>
    public bool TwoFactorSetupPending { get; private set; }
    public bool PasswordMustChange { get; private set; }

    /// <summary>Stripe checkout session that paid for this account (null for accounts not created by paid registration). Unique: one account per paid session.</summary>
    [JsonIgnore] public string? RegistrationSessionId { get; private set; }

    public User RegisteredBySession(string? sessionId)
    {
        RegistrationSessionId = string.IsNullOrWhiteSpace(sessionId) ? null : sessionId.Trim();
        return this;
    }

    /**
     * <summary>
     *     Update the username
     * </summary>
     * <param name="username">The new username</param>
     * <returns>The updated user</returns>
     */
    public User UpdateUsername(string username)
    {
        Username = username;
        return this;
    }

    /**
     * <summary>
     *     Update the password hash
     * </summary>
     * <param name="passwordHash">The new password hash</param>
     * <returns>The updated user</returns>
     */
    public User UpdatePasswordHash(string passwordHash)
    {
        PasswordHash = passwordHash;
        return this;
    }

    /**
     * <summary>
     *     Set the two-factor secret for the user
     * </summary>
     * <param name="secret">The Base32-encoded secret key</param>
     * <returns>The updated user</returns>
     */
    /// <summary>First sign-in: store the secret and require the user to confirm it before any token is issued.</summary>
    public User BeginTwoFactorSetup(string secret)
    {
        TwoFactorSecret = secret;
        TwoFactorSetupPending = true;
        return this;
    }

    public User SetTwoFactorSecret(string secret)
    {
        TwoFactorSecret = secret;
        return this;
    }

    /**
     * <summary>
     *     Enable two-factor authentication for the user
     * </summary>
     * <returns>The updated user</returns>
     */
    public User EnableTwoFactor()
    {
        if (string.IsNullOrEmpty(TwoFactorSecret))
            throw new InvalidOperationException("Cannot enable 2FA without a secret. Generate a secret first.");

        TwoFactorEnabled = true;
        TwoFactorSetupPending = false;
        return this;
    }

    /**
     * <summary>
     *     Disable two-factor authentication for the user
     * </summary>
     * <returns>The updated user</returns>
     */
    public User DisableTwoFactor()
    {
        TwoFactorEnabled = false;
        return this;
    }

    /**
     * <summary>
     *     Set whether the user must change their password on next login
     * </summary>
     * <param name="mustChange">True if password must be changed, false otherwise</param>
     * <returns>The updated user</returns>
     */
    public User SetPasswordMustChange(bool mustChange)
    {
        PasswordMustChange = mustChange;
        return this;
    }
}
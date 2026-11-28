namespace OsitoPolar.IAM.Service.Interfaces.REST.Resources;

/// <summary>
/// Resource for verifying a two-factor authentication code
/// </summary>
/// <param name="Username">The username of the user</param>
/// <param name="Code">The 6-digit TOTP code from Google Authenticator</param>
/// <param name="ChallengeToken">Short-lived token returned by sign-in; required only when TwoFactor:RequireChallenge=true</param>
public record VerifyTwoFactorResource(string Username, string Code, string? ChallengeToken = null);

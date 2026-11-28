namespace OsitoPolar.IAM.Service.Infrastructure.Tokens.JWT.Configuration;

/**
 * <summary>
 *     Token settings, bound from the TokenSettings configuration section.
 * </summary>
 */
public class TokenSettings
{
    public string Secret { get; set; } = string.Empty;

    /// <summary>Issuer written to (and expected in) tokens.</summary>
    public string Issuer { get; set; } = "ositopolar";

    /// <summary>Audience written to (and expected in) tokens.</summary>
    public string Audience { get; set; } = "ositopolar";

    /// <summary>When false, tokens without iss/aud are still accepted (rollout tolerance).</summary>
    public bool RequireIssuer { get; set; } = false;

    /// <summary>Comma-separated usernames that receive the admin role (set via environment).</summary>
    public string AdminUsernames { get; set; } = string.Empty;
}

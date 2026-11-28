namespace OsitoPolar.IAM.Service.Interfaces.REST.Resources;

/// <summary>
/// Resource containing just a username for API requests
/// </summary>
/// <param name="Username">The username of the user</param>
/// <param name="Code">Current 6-digit TOTP code; required by disable-2fa</param>
public record UsernameRequest(string Username, string? Code = null);

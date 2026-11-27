using OsitoPolar.IAM.Service.Domain.Model.Aggregates;

namespace OsitoPolar.IAM.Service.Application.Internal.OutboundServices;

/// <summary>Identity carried by a validated token.</summary>
public sealed record TokenPrincipal(int UserId, string Role);

/**
 * <summary>
 *     The token service interface
 * </summary>
 * <remarks>
 *     This interface is used to generate and validate JWT tokens
 * </remarks>
 */
public interface ITokenService
{
    /**
     * <summary>
     *     Generate a JWT token
     * </summary>
     * <param name="user">The user to generate the token for</param>
     * <param name="role">Optional role claim (owner, provider, technician, admin)</param>
     * <returns>The generated token</returns>
     */
    string GenerateToken(User user, string? role = null);

    /**
     * <summary>
     *     Validate a JWT token
     * </summary>
     * <param name="token">The token to validate</param>
     * <returns>The user id if the token is valid, null otherwise</returns>
     */
    Task<int?> ValidateToken(string token);

    /// <summary>Validate a JWT token and return user id and role, or null when invalid.</summary>
    Task<TokenPrincipal?> ValidateTokenPrincipal(string token);
}

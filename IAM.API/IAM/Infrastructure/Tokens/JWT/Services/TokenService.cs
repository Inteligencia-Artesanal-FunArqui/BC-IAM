using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OsitoPolar.IAM.Service.Application.Internal.OutboundServices;
using OsitoPolar.IAM.Service.Domain.Model.Aggregates;
using OsitoPolar.IAM.Service.Infrastructure.Tokens.JWT.Configuration;

namespace OsitoPolar.IAM.Service.Infrastructure.Tokens.JWT.Services;

/**
 * <summary>
 *     The token service
 * </summary>
 * <remarks>
 *     This class is used to generate and validate tokens
 * </remarks>
 */
public class TokenService(IOptions<TokenSettings> tokenSettings) : ITokenService
{
    private readonly TokenSettings _tokenSettings = tokenSettings.Value;

    /**
     * <summary>
     *     Generate token
     * </summary>
     * <param name="user">The user for token generation</param>
     * <returns>The generated Token</returns>
     */
    public string GenerateToken(User user, string? role = null)
    {
        var secret = _tokenSettings.Secret;
        var key = Encoding.ASCII.GetBytes(secret);
        var claims = new List<Claim>
        {
            new(ClaimTypes.Sid, user.Id.ToString()),
            new(ClaimTypes.Name, user.Username)
        };
        if (!string.IsNullOrWhiteSpace(role))
            claims.Add(new Claim(ClaimTypes.Role, role));
        var tokenDescriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = _tokenSettings.Issuer,
            Audience = _tokenSettings.Audience,
            Expires = DateTime.UtcNow.AddDays(7),
            SigningCredentials =
                new SigningCredentials(new SymmetricSecurityKey(key), 
                    SecurityAlgorithms.HmacSha256Signature)
        };
        var tokenHandler = new JsonWebTokenHandler();

        var token = tokenHandler.CreateToken(tokenDescriptor);
        return token;
    }

    public async Task<int?> ValidateToken(string token)
    {
        return (await ValidateTokenPrincipal(token))?.UserId;
    }

    /**
     * <summary>
     *     Validate a token and return the caller identity
     * </summary>
     * <param name="token">The token to validate</param>
     * <returns>User id and role if valid, null otherwise</returns>
     */
    public async Task<TokenPrincipal?> ValidateTokenPrincipal(string token)
    {
        if (string.IsNullOrEmpty(token))
            return null;

        var tokenHandler = new JsonWebTokenHandler();
        var key = Encoding.ASCII.GetBytes(_tokenSettings.Secret);
        try
        {
            var result = await tokenHandler.ValidateTokenAsync(token, new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(key),
                ValidateIssuer = false,
                ValidateAudience = false,
                ClockSkew = TimeSpan.Zero
            });

            if (!result.IsValid || result.SecurityToken is not JsonWebToken jwt)
                return null;

            var hasIssuer = !string.IsNullOrEmpty(jwt.Issuer);
            var audiences = jwt.Audiences.ToList();
            if (_tokenSettings.RequireIssuer && (!hasIssuer || audiences.Count == 0))
                return null;
            if (hasIssuer && jwt.Issuer != _tokenSettings.Issuer)
                return null;
            if (audiences.Count > 0 && !audiences.Contains(_tokenSettings.Audience))
                return null;

            if (!int.TryParse(jwt.Claims.FirstOrDefault(c => c.Type == ClaimTypes.Sid)?.Value, out var userId))
                return null;

            var role = jwt.Claims.FirstOrDefault(c => c.Type == ClaimTypes.Role)?.Value ?? string.Empty;
            return new TokenPrincipal(userId, role.ToLowerInvariant());
        }
        catch (Exception e)
        {
            Console.WriteLine($"[TokenService] Token validation failed: {e.GetType().Name}");
            return null;
        }
    }
}

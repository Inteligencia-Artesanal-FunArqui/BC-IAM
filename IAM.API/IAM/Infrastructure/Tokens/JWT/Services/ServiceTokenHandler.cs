using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OsitoPolar.IAM.Service.Infrastructure.Tokens.JWT.Configuration;

namespace OsitoPolar.IAM.Service.Infrastructure.Tokens.JWT.Services;

/// <summary>
/// Adds a short-lived role=service token to outgoing internal calls.
/// </summary>
public class ServiceTokenHandler(IOptions<TokenSettings> options) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Authorization ??= new AuthenticationHeaderValue("Bearer", CreateServiceToken());
        return base.SendAsync(request, cancellationToken);
    }

    private string CreateServiceToken()
    {
        var s = options.Value;
        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.Sid, "0"),
                new Claim(ClaimTypes.Name, "internal-service"),
                new Claim(ClaimTypes.Role, "service")
            }),
            Issuer = s.Issuer,
            Audience = s.Audience,
            Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.ASCII.GetBytes(s.Secret)), SecurityAlgorithms.HmacSha256Signature)
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}

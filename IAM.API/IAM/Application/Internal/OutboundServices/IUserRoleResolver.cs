using OsitoPolar.IAM.Service.Domain.Model.Aggregates;

namespace OsitoPolar.IAM.Service.Application.Internal.OutboundServices;

/// <summary>Resolves the role claim to embed in a user's token.</summary>
public interface IUserRoleResolver
{
    /// <returns>owner, provider, admin or null when no role can be determined.</returns>
    Task<string?> ResolveRoleAsync(User user);
}

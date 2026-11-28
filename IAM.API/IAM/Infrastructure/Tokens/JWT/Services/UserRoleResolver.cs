using Microsoft.Extensions.Options;
using OsitoPolar.IAM.Service.Application.Internal.OutboundServices;
using OsitoPolar.IAM.Service.Domain.Model.Aggregates;
using OsitoPolar.IAM.Service.Infrastructure.External.Http;
using OsitoPolar.IAM.Service.Infrastructure.Tokens.JWT.Configuration;

namespace OsitoPolar.IAM.Service.Infrastructure.Tokens.JWT.Services;

/// <summary>
/// Role comes from the profile the user owns (Profiles service); admin is
/// granted only to usernames listed in TokenSettings:AdminUsernames; technician comes from the WorkOrders link.
/// </summary>
public class UserRoleResolver(IProfilesHttpFacade profiles, IOptions<TokenSettings> settings, IWorkOrdersHttpFacade? workOrders = null) : IUserRoleResolver
{
    public async Task<string?> ResolveRoleAsync(User user)
    {
        var admins = settings.Value.AdminUsernames
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (admins.Contains(user.Username, StringComparer.OrdinalIgnoreCase))
            return "admin";

        if (await profiles.GetOwnerProfileForAuthByUserId(user.Id) != null)
            return "owner";
        if (await profiles.GetProviderProfileForAuthByUserId(user.Id) != null)
            return "provider";
        // A user linked to a technician in WorkOrders signs in with the technician role
        if (workOrders != null && await workOrders.GetTechnicianByUserId(user.Id) != null)
            return "technician";
        return null;
    }
}

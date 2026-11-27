using System.Reflection;
using OsitoPolar.IAM.Service.Infrastructure.Pipeline.Middleware.Attributes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OsitoPolar.IAM.Service.Infrastructure.Pipeline.Middleware;
using OsitoPolar.IAM.Service.Infrastructure.External.Http;
using OsitoPolar.IAM.Service.Infrastructure.Tokens.JWT.Configuration;
using OsitoPolar.IAM.Service.Infrastructure.Tokens.JWT.Services;
using OsitoPolar.IAM.Service.Interfaces.REST;
using OsitoPolar.IAM.Service.Interfaces.REST.Resources;
using OsitoPolar.IAM.Service.Application.Internal.OutboundServices;
using Xunit;

namespace IAM.Tests;

public class ContractTests
{
    private sealed class NoProfiles : IProfilesHttpFacade
    {
        public Task<(int ownerId, decimal balance, int planId, int maxUnits)?> GetOwnerProfileForAuthByUserId(int userId) => Task.FromResult<(int, decimal, int, int)?>(null);
        public Task<(int providerId, decimal balance, int planId, int maxClients, string companyName)?> GetProviderProfileForAuthByUserId(int userId) => Task.FromResult<(int, decimal, int, int, string)?>(null);
        public Task<bool> CheckOwnerEmailExists(string email) => throw new NotImplementedException();
        public Task<bool> CheckProviderEmailExists(string email) => throw new NotImplementedException();
        public Task<int> CreateOwnerProfile(int userId, string firstName, string lastName, string email, string street, string number, string city, string postalCode, string country, int planId, int maxUnits) => throw new NotImplementedException();
        public Task<int> CreateProviderProfile(int userId, string companyName, string firstName, string lastName, string email, string street, string number, string city, string postalCode, string country, int planId, int maxClients, string taxId) => throw new NotImplementedException();
        public Task<(int ownerId, int planId, decimal balance, int maxUnits)?> GetOwnerDataByUserId(int userId) => throw new NotImplementedException();
        public Task<(int providerId, int planId, decimal balance, int maxClients, string companyName)?> GetProviderDataByUserId(int userId) => throw new NotImplementedException();
    }

    private sealed class Techs(int? technicianId) : IWorkOrdersHttpFacade
    {
        public Task<(int technicianId, int companyId, string name)?> GetTechnicianByUserId(int userId) =>
            Task.FromResult<(int, int, string)?>(technicianId is null ? null : (technicianId.Value, 1, "Ana"));
    }

    private static OsitoPolar.IAM.Service.Domain.Model.Aggregates.User User(int id)
    {
        var u = new OsitoPolar.IAM.Service.Domain.Model.Aggregates.User("tech@x.com", "hash");
        typeof(OsitoPolar.IAM.Service.Domain.Model.Aggregates.User).GetField("<Id>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(u, id);
        return u;
    }

    [Fact]
    public async Task Resolver_LinkedTechnician_GivesTechnicianRole()
    {
        var r = new UserRoleResolver(new NoProfiles(), Options.Create(new TokenSettings()), new Techs(4));
        Assert.Equal("technician", await r.ResolveRoleAsync(User(9)));
    }

    [Fact]
    public async Task Resolver_NoLink_StaysNull()
    {
        var r = new UserRoleResolver(new NoProfiles(), Options.Create(new TokenSettings()), new Techs(null));
        Assert.Null(await r.ResolveRoleAsync(User(9)));
    }

    [Fact]
    public async Task Resolver_WithoutWorkOrdersFacade_StillWorks()
    {
        var r = new UserRoleResolver(new NoProfiles(), Options.Create(new TokenSettings()));
        Assert.Null(await r.ResolveRoleAsync(User(9)));
    }

    [Fact]
    public void Contact_ReturnsConfiguredCompany_AndIsAnonymous()
    {
        var c = new ContactController(Options.Create(new ContactSettings { Company = "Acme", Email = "hi@acme.test" }));
        var body = Assert.IsType<ContactSettings>(Assert.IsType<OkObjectResult>(c.GetContact()).Value);
        Assert.Equal("Acme", body.Company);
        Assert.NotEmpty(typeof(ContactController).GetMethod("GetContact")!.GetCustomAttributes<AllowAnonymousAttribute>());
    }

    [Fact]
    public async Task SignUp_WithoutPlan_Returns400WithGuidance()
    {
        var c = new AuthenticationController(null!, null!, null!, null!, null!, null!, null!, null!, NullLogger<AuthenticationController>.Instance,
            new TwoFactorGuard(new TwoFactorSettings(), "unit-test-secret-unit-test-secret-1234"));
        var r = await c.SignUp(new SignUpResource("a", "b"));
        var obj = Assert.IsType<ObjectResult>(r);
        Assert.Equal(400, obj.StatusCode);
        Assert.Contains("planId", Assert.IsType<ProblemDetails>(obj.Value).Detail);
    }

    [Fact]
    public void SignUp_Route_IsAnonymousPost()
    {
        var m = typeof(AuthenticationController).GetMethod("SignUp")!;
        Assert.Contains("sign-up", m.GetCustomAttributes<HttpPostAttribute>().Select(a => a.Template));
        Assert.NotEmpty(m.GetCustomAttributes<AllowAnonymousAttribute>());
    }
}

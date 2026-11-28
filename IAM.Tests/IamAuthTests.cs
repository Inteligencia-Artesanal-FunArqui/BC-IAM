using System.Reflection;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OsitoPolar.IAM.Service.Application.Internal.OutboundServices;
using OsitoPolar.IAM.Service.Domain.Model.Aggregates;
using OsitoPolar.IAM.Service.Infrastructure.External.Http;
using OsitoPolar.IAM.Service.Infrastructure.Pipeline.Middleware;
using OsitoPolar.IAM.Service.Infrastructure.Pipeline.Middleware.Attributes;
using OsitoPolar.IAM.Service.Infrastructure.Tokens.JWT.Configuration;
using OsitoPolar.IAM.Service.Infrastructure.Tokens.JWT.Services;
using OsitoPolar.IAM.Service.Interfaces.REST;
using OsitoPolar.IAM.Service.Interfaces.REST.Resources;
using Xunit;

namespace IAM.Tests;

public class IamAuthTests
{
    private const string Secret = "unit-test-secret-unit-test-secret-1234";

    private static TokenSettings Settings(bool require = false, string admins = "") =>
        new() { Secret = Secret, RequireIssuer = require, AdminUsernames = admins };

    private static TokenService Tokens(bool require = false) => new(Options.Create(Settings(require)));

    private static User UserWithId(int id, string username)
    {
        var u = new User(username, "hash");
        typeof(User).GetField("<Id>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(u, id);
        return u;
    }

    private static JsonWebToken Read(string token) => new JsonWebTokenHandler().ReadJsonWebToken(token);

    // ---- token issuing / validation ----

    [Fact]
    public void GenerateToken_IncludesRoleIssuerAndAudience()
    {
        var jwt = Read(Tokens().GenerateToken(UserWithId(7, "ana@x.com"), "owner"));

        Assert.Equal("ositopolar", jwt.Issuer);
        Assert.Contains("ositopolar", jwt.Audiences);
        Assert.Equal("owner", jwt.Claims.First(c => c.Type == ClaimTypes.Role).Value);
        Assert.Equal("7", jwt.Claims.First(c => c.Type == ClaimTypes.Sid).Value);
    }

    [Fact]
    public void GenerateToken_WithoutRole_HasNoRoleClaim()
    {
        var jwt = Read(Tokens().GenerateToken(UserWithId(7, "ana@x.com")));
        Assert.DoesNotContain(jwt.Claims, c => c.Type == ClaimTypes.Role);
    }

    [Fact]
    public async Task IssuedToken_RoundTripsThroughValidateTokenPrincipal()
    {
        var svc = Tokens(require: true);
        var principal = await svc.ValidateTokenPrincipal(svc.GenerateToken(UserWithId(7, "ana@x.com"), "provider"));

        Assert.NotNull(principal);
        Assert.Equal(7, principal!.UserId);
        Assert.Equal("provider", principal.Role);
    }

    private static string LegacyToken()
    {
        var d = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(new[] { new Claim(ClaimTypes.Sid, "3"), new Claim(ClaimTypes.Name, "old") }),
            Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.ASCII.GetBytes(Secret)), SecurityAlgorithms.HmacSha256Signature)
        };
        return new JsonWebTokenHandler().CreateToken(d);
    }

    [Fact]
    public async Task LegacyTokenWithoutIssAud_AcceptedByDefault()
    {
        var principal = await Tokens().ValidateTokenPrincipal(LegacyToken());
        Assert.Equal(3, principal!.UserId);
        Assert.Equal("", principal.Role);
    }

    [Fact]
    public async Task LegacyTokenWithoutIssAud_RejectedWhenIssuerRequired()
    {
        Assert.Null(await Tokens(require: true).ValidateTokenPrincipal(LegacyToken()));
    }

    // ---- role resolution ----

    private sealed class StubProfiles(bool owner, bool provider) : IProfilesHttpFacade
    {
        public Task<(int ownerId, decimal balance, int planId, int maxUnits)?> GetOwnerProfileForAuthByUserId(int userId) =>
            Task.FromResult<(int, decimal, int, int)?>(owner ? (1, 0m, 1, 1) : null);
        public Task<(int providerId, decimal balance, int planId, int maxClients, string companyName)?> GetProviderProfileForAuthByUserId(int userId) =>
            Task.FromResult<(int, decimal, int, int, string)?>(provider ? (1, 0m, 1, 1, "c") : null);
        public Task<bool> CheckOwnerEmailExists(string email) => throw new NotImplementedException();
        public Task<bool> CheckProviderEmailExists(string email) => throw new NotImplementedException();
        public Task<int> CreateOwnerProfile(int userId, string firstName, string lastName, string email, string street, string number, string city, string postalCode, string country, int planId, int maxUnits) => throw new NotImplementedException();
        public Task<int> CreateProviderProfile(int userId, string companyName, string firstName, string lastName, string email, string street, string number, string city, string postalCode, string country, int planId, int maxClients, string taxId) => throw new NotImplementedException();
        public Task<(int ownerId, int planId, decimal balance, int maxUnits)?> GetOwnerDataByUserId(int userId) => throw new NotImplementedException();
        public Task<(int providerId, int planId, decimal balance, int maxClients, string companyName)?> GetProviderDataByUserId(int userId) => throw new NotImplementedException();
    }

    private static UserRoleResolver Resolver(bool owner, bool provider, string admins = "") =>
        new(new StubProfiles(owner, provider), Options.Create(Settings(admins: admins)));

    [Fact]
    public async Task Resolver_OwnerProfile_GivesOwner() =>
        Assert.Equal("owner", await Resolver(true, false).ResolveRoleAsync(UserWithId(1, "a")));

    [Fact]
    public async Task Resolver_ProviderProfile_GivesProvider() =>
        Assert.Equal("provider", await Resolver(false, true).ResolveRoleAsync(UserWithId(1, "a")));

    [Fact]
    public async Task Resolver_NoProfile_GivesNull() =>
        Assert.Null(await Resolver(false, false).ResolveRoleAsync(UserWithId(1, "a")));

    [Fact]
    public async Task Resolver_ConfiguredAdminUsername_GivesAdmin() =>
        Assert.Equal("admin", await Resolver(true, false, "root@x.com, boss@x.com").ResolveRoleAsync(UserWithId(1, "BOSS@x.com")));

    // ---- controllers ----

    private static T WithCaller<T>(T controller, int id, string username, string role) where T : ControllerBase
    {
        var http = new DefaultHttpContext();
        http.Items["User"] = UserWithId(id, username);
        http.Items["Role"] = role;
        controller.ControllerContext = new ControllerContext { HttpContext = http };
        return controller;
    }

    private static AuthenticationController AuthController() =>
        new(null!, null!, null!, null!, null!, null!, null!, null!, NullLogger<AuthenticationController>.Instance,
            new TwoFactorGuard(new TwoFactorSettings(), "unit-test-secret-unit-test-secret-1234"));

    private static UsersController UsersCtl() => new(null!, null!, null!, null!, null!);

    [Theory]
    [InlineData("EnableTwoFactor")]
    [InlineData("DisableTwoFactor")]
    [InlineData("GetTwoFactorStatus")]
    [InlineData("InitiateTwoFactor")]
    public void TwoFactorManagementEndpoints_AreNotAnonymous(string action)
    {
        var m = typeof(AuthenticationController).GetMethod(action, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)!;
        Assert.Empty(m.GetCustomAttributes<AllowAnonymousAttribute>());
    }

    [Theory]
    [InlineData("SignIn")]
    [InlineData("VerifyTwoFactor")]
    public void LoginEndpoints_StayAnonymous(string action)
    {
        var m = typeof(AuthenticationController).GetMethod(action, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)!;
        Assert.NotEmpty(m.GetCustomAttributes<AllowAnonymousAttribute>());
    }

    [Fact]
    public async Task EnableTwoFactor_ForAnotherUsername_Returns403()
    {
        var c = WithCaller(AuthController(), 1, "alice", "owner");
        var r = await c.EnableTwoFactor(new VerifyTwoFactorResource("bob", "123456"));
        Assert.Equal(403, Assert.IsType<ObjectResult>(r).StatusCode);
    }

    [Fact]
    public async Task DisableTwoFactor_ForAnotherUsername_Returns403()
    {
        var c = WithCaller(AuthController(), 1, "alice", "admin");
        var r = await c.DisableTwoFactor(new UsernameRequest("bob"));
        Assert.Equal(403, Assert.IsType<ObjectResult>(r).StatusCode);
    }

    [Fact]
    public async Task TwoFactorStatus_ForAnotherUsername_Returns403()
    {
        var c = WithCaller(AuthController(), 1, "alice", "owner");
        var r = await c.GetTwoFactorStatus("bob");
        Assert.Equal(403, Assert.IsType<ObjectResult>(r).StatusCode);
    }

    [Fact]
    public async Task InitiateTwoFactor_ForAnotherUsername_Returns403()
    {
        var c = WithCaller(AuthController(), 1, "alice", "owner");
        var r = await c.InitiateTwoFactor(new UsernameRequest("bob"));
        Assert.Equal(403, Assert.IsType<ObjectResult>(r).StatusCode);
    }

    [Fact]
    public async Task GetUserById_OtherUser_NonAdmin_Returns403()
    {
        var c = WithCaller(UsersCtl(), 5, "ana", "owner");
        var r = await c.GetUserById(6);
        Assert.Equal(403, Assert.IsType<ObjectResult>(r).StatusCode);
    }

    [Fact]
    public async Task GetAllUsers_NonAdmin_Returns403()
    {
        var c = WithCaller(UsersCtl(), 5, "ana", "provider");
        var r = await c.GetAllUsers();
        Assert.Equal(403, Assert.IsType<ObjectResult>(r).StatusCode);
    }
}

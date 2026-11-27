using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using OsitoPolar.IAM.Service.Application.Internal.CommandServices;
using OsitoPolar.IAM.Service.Application.Internal.OutboundServices;
using OsitoPolar.IAM.Service.Domain.Model.Aggregates;
using OsitoPolar.IAM.Service.Domain.Model.Commands;
using OsitoPolar.IAM.Service.Domain.Repositories;
using OsitoPolar.IAM.Service.Domain.Services;
using OsitoPolar.IAM.Service.Interfaces.REST;
using OsitoPolar.IAM.Service.Interfaces.REST.Resources;
using OsitoPolar.IAM.Service.Shared.Domain.Repositories;
using Xunit;

namespace IAM.Tests;

/// <summary>B8: persisted initiate-2fa secret, setup that cannot be skipped, disable-2fa that needs a code.</summary>
public class TwoFactorHardeningTests
{
    private const string Secret = "JBSWY3DPEHPK3PXP";

    private sealed class Repo(params User[] users) : IUserRepository
    {
        public int Updates;
        public Task<User?> FindByUsernameAsync(string username) =>
            Task.FromResult(users.FirstOrDefault(u => u.Username.Equals(username, StringComparison.OrdinalIgnoreCase)));
        public bool ExistsByUsername(string username) => users.Any(u => u.Username == username);
        public Task AddAsync(User entity) => throw new NotImplementedException();
        public Task<User?> FindByIdAsync(int id) => throw new NotImplementedException();
        public void Update(User entity) => Updates++;
        public void Remove(User entity) => throw new NotImplementedException();
        public Task<IEnumerable<User>> ListAsync() => throw new NotImplementedException();
    }

    private sealed class Uow : IUnitOfWork { public int Completed; public Task CompleteAsync() { Completed++; return Task.CompletedTask; } }

    private sealed class Totp(string validCode = "123456") : ITwoFactorService
    {
        public TwoFactorSetupResult GenerateTwoFactorSecret(string username) => new() { Secret = "NEWSECRETNEWSECR", QrCodeDataUrl = "data:new", ManualEntryKey = "NEW" };
        public bool ValidateTwoFactorCode(string secret, string code) => code == validCode;
    }

    private sealed class Hash : IHashingService
    {
        public string HashPassword(string password) => password;
        public bool VerifyPassword(string password, string passwordHash) => password == passwordHash;
    }

    private sealed class Tokens : ITokenService
    {
        public string GenerateToken(User user, string? role = null) => "jwt";
        public Task<int?> ValidateToken(string token) => throw new NotImplementedException();
        public Task<OsitoPolar.IAM.Service.Infrastructure.Tokens.JWT.Services.TokenPrincipal?> ValidateTokenPrincipal(string token) => throw new NotImplementedException();
    }

    private sealed class Roles : IUserRoleResolver { public Task<string?> ResolveRoleAsync(User user) => Task.FromResult<string?>("owner"); }

    private static UserCommandService Svc(Repo repo, Uow uow) =>
        new(repo, new Tokens(), new Hash(), uow, new Totp(), null!, null!, new Roles());

    // ---------- sign-in: setup cannot be skipped ----------

    [Fact]
    public async Task SignIn_FirstTime_StoresSecret_AndMarksSetupPending_NoToken()
    {
        var u = new User("alice", "pw"); var repo = new Repo(u);
        var (_, token) = await Svc(repo, new Uow()).Handle(new SignInCommand("alice", "pw"));
        Assert.Empty(token);
        Assert.NotNull(u.TwoFactorSecret);
        Assert.True(u.TwoFactorSetupPending);
    }

    [Fact]
    public async Task SignIn_SecondTime_BeforeSetupIsConfirmed_StillRequiresSetup()
    {
        var u = new User("alice", "pw"); var svc = Svc(new Repo(u), new Uow());
        await svc.Handle(new SignInCommand("alice", "pw"));
        var (_, token) = await svc.Handle(new SignInCommand("alice", "pw"));
        Assert.Empty(token); // used to issue a JWT: setup was skippable
    }

    [Fact]
    public async Task SignIn_AfterConfirmation_Then_Disable_AllowsPasswordLogin()
    {
        var u = new User("alice", "pw"); var svc = Svc(new Repo(u), new Uow());
        await svc.Handle(new SignInCommand("alice", "pw"));
        u.EnableTwoFactor();
        Assert.False(u.TwoFactorSetupPending);
        u.DisableTwoFactor(); // a deliberate opt-out through settings stays possible
        Assert.Equal("jwt", (await svc.Handle(new SignInCommand("alice", "pw"))).token);
    }

    [Fact]
    public async Task SignIn_LegacyUserWithSecretAndNoPendingFlag_StillLogsIn()
    {
        var u = new User("demo", "pw"); u.SetTwoFactorSecret(Secret); // e.g. demo accounts prepared before B8
        Assert.Equal("jwt", (await Svc(new Repo(u), new Uow()).Handle(new SignInCommand("demo", "pw"))).token);
    }

    // ---------- initiate-2fa persists the secret ----------

    private static AuthenticationController Ctl(Repo repo, Uow uow, User? caller, ITwoFactorService? tf = null, TwoFactorGuard? guard = null, IUserCommandService? users = null)
    {
        var c = new AuthenticationController(users ?? Svc(repo, uow), null!, tf ?? new Totp(), repo, null!, null!, uow, null!,
            NullLogger<AuthenticationController>.Instance,
            guard ?? new TwoFactorGuard(new TwoFactorSettings(), "unit-test-secret-unit-test-secret-1234"))
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        if (caller != null) c.HttpContext.Items["User"] = caller;
        return c;
    }

    private static int? Status(IActionResult r) => (r as ObjectResult)?.StatusCode ?? (r as StatusCodeResult)?.StatusCode;

    [Fact]
    public async Task Initiate_WhileOff_PersistsTheShownSecret_SoEnableCanSucceed()
    {
        var u = new User("alice", "pw"); u.SetTwoFactorSecret(Secret);
        var repo = new Repo(u); var uow = new Uow();
        var r = await Ctl(repo, uow, u).InitiateTwoFactor(new UsernameRequest("alice"));
        Assert.Equal(200, Status(r) ?? 200);
        Assert.Equal("NEWSECRETNEWSECR", u.TwoFactorSecret); // the one whose QR was returned
        Assert.True(repo.Updates > 0 && uow.Completed > 0);
    }

    [Fact]
    public async Task Initiate_WhileEnabled_Returns409_AndKeepsTheSecret()
    {
        var u = new User("alice", "pw"); u.SetTwoFactorSecret(Secret); u.EnableTwoFactor();
        var r = await Ctl(new Repo(u), new Uow(), u).InitiateTwoFactor(new UsernameRequest("alice"));
        Assert.Equal(409, Status(r));
        Assert.Equal(Secret, u.TwoFactorSecret);
    }

    // ---------- disable-2fa needs a valid code ----------

    private sealed class Users : IUserCommandService
    {
        public int Disabled;
        public Task Handle(DisableTwoFactorCommand command) { Disabled++; return Task.CompletedTask; }
        public Task<(User user, string token)> Handle(SignInCommand command) => throw new NotImplementedException();
        public Task Handle(SignUpCommand command) => throw new NotImplementedException();
        public Task Handle(EnableTwoFactorCommand command) => throw new NotImplementedException();
        public Task<(User user, string token)> Handle(VerifyTwoFactorCommand command) => throw new NotImplementedException();
    }

    private static User Enabled() { var u = new User("alice", "pw"); u.SetTwoFactorSecret(Secret); u.EnableTwoFactor(); return u; }

    [Fact]
    public async Task Disable_WithoutCode_Is400_AndDoesNothing()
    {
        var users = new Users(); var u = Enabled();
        Assert.Equal(400, Status(await Ctl(new Repo(u), new Uow(), u, users: users).DisableTwoFactor(new UsernameRequest("alice"))));
        Assert.Equal(0, users.Disabled);
    }

    [Fact]
    public async Task Disable_WithWrongCode_Is401_AndDoesNothing()
    {
        var users = new Users(); var u = Enabled();
        Assert.Equal(401, Status(await Ctl(new Repo(u), new Uow(), u, users: users).DisableTwoFactor(new UsernameRequest("alice", "000000"))));
        Assert.Equal(0, users.Disabled);
    }

    [Fact]
    public async Task Disable_WithValidCode_Disables()
    {
        var users = new Users(); var u = Enabled();
        var r = await Ctl(new Repo(u), new Uow(), u, users: users).DisableTwoFactor(new UsernameRequest("alice", "123456"));
        Assert.Equal(200, Status(r) ?? 200);
        Assert.Equal(1, users.Disabled);
    }

    [Fact]
    public async Task Disable_WrongCodesAreRateLimited()
    {
        var users = new Users(); var u = Enabled();
        var g = new TwoFactorGuard(new TwoFactorSettings(), "unit-test-secret-unit-test-secret-1234");
        for (var i = 0; i < 5; i++)
            Assert.Equal(401, Status(await Ctl(new Repo(u), new Uow(), u, guard: g, users: users).DisableTwoFactor(new UsernameRequest("alice", "000000"))));
        Assert.Equal(429, Status(await Ctl(new Repo(u), new Uow(), u, guard: g, users: users).DisableTwoFactor(new UsernameRequest("alice", "123456"))));
        Assert.Equal(0, users.Disabled);
    }
}

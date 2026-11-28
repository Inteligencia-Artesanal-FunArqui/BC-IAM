using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using OsitoPolar.IAM.Service.Application.Internal.OutboundServices;
using OsitoPolar.IAM.Service.Domain.Model.Aggregates;
using OsitoPolar.IAM.Service.Domain.Model.Commands;
using OsitoPolar.IAM.Service.Domain.Services;
using OsitoPolar.IAM.Service.Interfaces.REST;
using OsitoPolar.IAM.Service.Interfaces.REST.Resources;
using Xunit;

namespace IAM.Tests;

public class TwoFactorGuardTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static TwoFactorGuard Guard(Clock c, bool require = false) =>
        new(new TwoFactorSettings { RequireChallenge = require }, "unit-test-secret-unit-test-secret-1234", c);

    // ---- challenge token ----

    [Fact]
    public void Challenge_RoundTrips_ForSameUser()
    {
        var g = Guard(new Clock());
        Assert.True(g.ValidateChallenge(g.IssueChallenge("Alice"), "alice"));
    }

    [Fact]
    public void Challenge_RejectedForOtherUser_Tampered_Expired_Missing()
    {
        var clock = new Clock();
        var g = Guard(clock);
        var token = g.IssueChallenge("alice");
        Assert.False(g.ValidateChallenge(token, "bob"));
        Assert.False(g.ValidateChallenge(token + "x", "alice"));
        Assert.False(g.ValidateChallenge("", "alice"));
        Assert.False(g.ValidateChallenge(null, "alice"));
        clock.Now = clock.Now.AddMinutes(6);
        Assert.False(g.ValidateChallenge(token, "alice"));
    }

    [Fact]
    public void Challenge_SignedWithDifferentSecret_IsRejected()
    {
        var clock = new Clock();
        var other = new TwoFactorGuard(new TwoFactorSettings(), "another-secret-another-secret-123456", clock);
        Assert.False(Guard(clock).ValidateChallenge(other.IssueChallenge("alice"), "alice"));
    }

    // ---- attempt limiter ----

    [Fact]
    public void FiveFailures_BlockUntilWindowPasses_AndSuccessResets()
    {
        var clock = new Clock();
        var g = Guard(clock);
        for (var i = 0; i < 4; i++) g.RecordFailure("alice");
        Assert.False(g.IsBlocked("alice"));
        g.RecordFailure("alice");
        Assert.True(g.IsBlocked("alice"));
        Assert.False(g.IsBlocked("bob"));
        clock.Now = clock.Now.AddMinutes(11);
        Assert.False(g.IsBlocked("alice"));

        for (var i = 0; i < 4; i++) g.RecordFailure("alice");
        g.Reset("alice");
        g.RecordFailure("alice");
        Assert.False(g.IsBlocked("alice"));
    }

    // ---- controller ----

    private sealed class FakeUsers(bool codeIsValid) : IUserCommandService
    {
        public int VerifyCalls;
        public Task<(User user, string token)> Handle(VerifyTwoFactorCommand command)
        {
            VerifyCalls++;
            if (!codeIsValid) throw new Exception("Invalid 2FA code");
            return Task.FromResult((new User(command.Username, "h"), "jwt"));
        }
        public Task<(User user, string token)> Handle(SignInCommand command) => throw new NotImplementedException();
        public Task Handle(SignUpCommand command) => throw new NotImplementedException();
        public Task Handle(EnableTwoFactorCommand command) => throw new NotImplementedException();
        public Task Handle(DisableTwoFactorCommand command) => throw new NotImplementedException();
    }

    private static AuthenticationController Ctl(IUserCommandService users, TwoFactorGuard guard) =>
        new(users, null!, null!, null!, null!, null!, null!, null!, NullLogger<AuthenticationController>.Instance, guard)
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };

    private static int? Status(IActionResult r) => (r as ObjectResult)?.StatusCode ?? (r as StatusCodeResult)?.StatusCode;

    [Fact]
    public async Task Verify_WithoutChallenge_WorksWhenNotRequired()
    {
        var users = new FakeUsers(true);
        await Ctl(users, Guard(new Clock())).VerifyTwoFactor(new VerifyTwoFactorResource("alice", "123456"));
        Assert.Equal(1, users.VerifyCalls); // reached the code check (profile lookup is not under test)
    }

    [Fact]
    public async Task Verify_WithoutChallenge_Returns401WhenRequired_AndNeverChecksCode()
    {
        var users = new FakeUsers(true);
        var r = await Ctl(users, Guard(new Clock(), require: true)).VerifyTwoFactor(new VerifyTwoFactorResource("alice", "123456"));
        Assert.Equal(401, Status(r));
        Assert.Equal(0, users.VerifyCalls);
    }

    [Fact]
    public async Task Verify_WithValidChallenge_WorksWhenRequired()
    {
        var g = Guard(new Clock(), require: true);
        var users = new FakeUsers(true);
        await Ctl(users, g).VerifyTwoFactor(new VerifyTwoFactorResource("alice", "123456", g.IssueChallenge("alice")));
        Assert.Equal(1, users.VerifyCalls);
    }

    [Fact]
    public async Task Verify_SixthAttemptAfterFiveBadCodes_Returns429_EvenWithCorrectCode()
    {
        var clock = new Clock();
        var g = Guard(clock);
        var bad = new FakeUsers(false);
        for (var i = 0; i < 5; i++)
            Assert.Equal(400, Status(await Ctl(bad, g).VerifyTwoFactor(new VerifyTwoFactorResource("alice", "000000"))));

        var good = new FakeUsers(true);
        var r = await Ctl(good, g).VerifyTwoFactor(new VerifyTwoFactorResource("alice", "123456"));
        Assert.Equal(429, Status(r));
        Assert.Equal(0, good.VerifyCalls);
    }
}

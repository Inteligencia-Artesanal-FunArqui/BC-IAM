using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using OsitoPolar.IAM.Service.Application.Internal.CommandServices;
using OsitoPolar.IAM.Service.Application.Internal.OutboundServices;
using OsitoPolar.IAM.Service.Domain.Model.Aggregates;
using OsitoPolar.IAM.Service.Domain.Model.Commands;
using OsitoPolar.IAM.Service.Domain.Repositories;
using OsitoPolar.IAM.Service.Domain.Services;
using OsitoPolar.IAM.Service.Infrastructure.External.Http;
using OsitoPolar.IAM.Service.Interfaces.REST.Resources;
using OsitoPolar.IAM.Service.Shared.Domain.Repositories;
using Xunit;

namespace IAM.Tests;

/// <summary>Paid registration: Profiles payload mapping and idempotent complete-registration (keyed by the Stripe session id).</summary>
public class RegistrationTests
{
    // ---- IAM -> Profiles payload ----

    private sealed class Capture(HttpStatusCode status = HttpStatusCode.Created) : HttpMessageHandler
    {
        public string? Path; public string? Body;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Path = request.RequestUri!.AbsolutePath; Body = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent("{\"id\":55}") };
        }
    }

    private static ProfilesHttpFacade Facade(Capture h) =>
        new(new HttpClient(h) { BaseAddress = new Uri("http://profiles") }, NullLogger<ProfilesHttpFacade>.Instance);

    [Fact]
    public async Task Provider_profile_payload_carries_the_contact_names_Profiles_binds()
    {
        var h = new Capture();
        var id = await Facade(h).CreateProviderProfile(9, "Acme", "Ana", "Lopez", "a@x.com", "s", "1", "Lima", "15000", "PE", 5, 10, "20123456789");

        Assert.Equal(55, id);
        Assert.Equal("/api/v1/profiles/providers", h.Path);
        using var doc = JsonDocument.Parse(h.Body!);
        Assert.Equal("Ana", doc.RootElement.GetProperty("contactFirstName").GetString());
        Assert.Equal("Lopez", doc.RootElement.GetProperty("contactLastName").GetString());
        Assert.Equal("Acme", doc.RootElement.GetProperty("companyName").GetString());
    }

    [Fact]
    public async Task Profile_creation_answering_409_counts_as_already_existing_not_as_failure()
    {
        var id = await Facade(new Capture(HttpStatusCode.Conflict)).CreateOwnerProfile(9, "Ana", "Lopez", "a@x.com", "s", "1", "Lima", "15000", "PE", 1, 3);
        Assert.Equal(ProfilesHttpFacade.ProfileAlreadyExists, id);
        Assert.NotEqual(0, id);
    }

    // ---- complete-registration ----

    private sealed class Sessions(RegistrationSession? s) : IRegistrationSessionVerifier
    {
        public Task<RegistrationSession?> GetAsync(string sessionId, CancellationToken ct = default) => Task.FromResult(s);
    }

    private sealed class Store
    {
        public readonly List<User> Users = new();
        public readonly List<SignUpCommand> SignUps = new();
        public int ProfileCalls; public bool ProfilesDown;
    }

    private sealed class Repo(Store s) : IUserRepository
    {
        public Task<User?> FindByUsernameAsync(string username) => Task.FromResult(s.Users.FirstOrDefault(u => u.Username == username));
        public bool ExistsByUsername(string username) => s.Users.Any(u => u.Username == username);
        public Task<User?> FindByRegistrationSessionAsync(string sessionId) => Task.FromResult(s.Users.FirstOrDefault(u => u.RegistrationSessionId == sessionId));
        public Task AddAsync(User entity) => throw new NotImplementedException();
        public Task<User?> FindByIdAsync(int id) => throw new NotImplementedException();
        public void Update(User entity) { }
        public void Remove(User entity) { }
        public Task<IEnumerable<User>> ListAsync() => throw new NotImplementedException();
    }

    private sealed class Users(Store s) : IUserCommandService
    {
        public Task<(User user, string token)> Handle(SignInCommand command) => throw new NotImplementedException();
        public Task Handle(SignUpCommand c)
        {
            s.SignUps.Add(c);
            var u = new User(c.Username, "hash").RegisteredBySession(c.RegistrationSessionId);
            typeof(User).GetField("<Id>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(u, 100 + s.Users.Count);
            s.Users.Add(u);
            return Task.CompletedTask;
        }
        public Task<(User user, string token)> Handle(VerifyTwoFactorCommand command) => throw new NotImplementedException();
        public Task Handle(EnableTwoFactorCommand command) => throw new NotImplementedException();
        public Task Handle(DisableTwoFactorCommand command) => throw new NotImplementedException();
    }

    private sealed class Profiles(Store s) : IProfilesHttpFacade
    {
        public Task<(int ownerId, decimal balance, int planId, int maxUnits)?> GetOwnerProfileForAuthByUserId(int userId) => throw new NotImplementedException();
        public Task<(int providerId, decimal balance, int planId, int maxClients, string companyName)?> GetProviderProfileForAuthByUserId(int userId) => throw new NotImplementedException();
        public Task<bool> CheckOwnerEmailExists(string email) => throw new NotImplementedException();
        public Task<bool> CheckProviderEmailExists(string email) => throw new NotImplementedException();
        public Task<int> CreateOwnerProfile(int userId, string firstName, string lastName, string email, string street, string number, string city, string postalCode, string country, int planId, int maxUnits)
        { s.ProfileCalls++; return Task.FromResult(s.ProfilesDown ? 0 : s.ProfileCalls == 1 ? 7 : ProfilesHttpFacade.ProfileAlreadyExists); }
        public Task<int> CreateProviderProfile(int userId, string companyName, string firstName, string lastName, string email, string street, string number, string city, string postalCode, string country, int planId, int maxClients, string taxId)
        { s.ProfileCalls++; return Task.FromResult(s.ProfilesDown ? 0 : s.ProfileCalls == 1 ? 8 : ProfilesHttpFacade.ProfileAlreadyExists); }
        public Task<(int ownerId, int planId, decimal balance, int maxUnits)?> GetOwnerDataByUserId(int userId) => throw new NotImplementedException();
        public Task<(int providerId, int planId, decimal balance, int maxClients, string companyName)?> GetProviderDataByUserId(int userId) => throw new NotImplementedException();
    }

    private sealed class Subs : ISubscriptionsHttpFacade
    {
        public Task<(int planId, string planName, decimal price, string currency, int? maxEquipment, int? maxClients)?> GetFullSubscriptionData(int planId) => throw new NotImplementedException();
        public Task<(int planId, string planName, decimal price, string currency, int? maxEquipment, int? maxClients)?> GetSubscriptionDataById(int planId) =>
            Task.FromResult<(int, string, decimal, string, int?, int?)?>((planId, "Plan", 10m, "usd", 5, null));
        public Task<(int? maxEquipment, int? maxClients)?> GetSubscriptionLimits(int planId) => Task.FromResult<(int?, int?)?>((5, 20));
    }

    private static (CompleteRegistrationService svc, Store store) Build(RegistrationSession? session, Store? store = null)
    {
        store ??= new Store();
        return (new CompleteRegistrationService(new Sessions(session), new Users(store), new Repo(store), new Profiles(store), new Subs(), NullLogger<CompleteRegistrationService>.Instance), store);
    }

    private static readonly RegistrationSession Paid = new(true, "registration", 4, "Provider");

    private static CompleteRegistrationResource Form(string session = "cs_1", string? password = null, string? company = "Acme") =>
        new(session, "ana@x.com", "Ana", "Lopez", "ana@x.com", "Calle", "1", "Lima", "15000", "PE", company, "20123456789", password);

    private static JsonElement Json(CompleteRegistrationResult r) => JsonSerializer.SerializeToElement(r.Body);

    [Fact]
    public async Task Unpaid_or_foreign_sessions_are_rejected_without_creating_anything()
    {
        foreach (var s in new RegistrationSession?[] { null, new(false, "registration", 4, "Provider"), new(true, "service", 4, "Provider") })
        {
            var (svc, store) = Build(s);
            Assert.Equal(400, (await svc.CompleteAsync(Form())).StatusCode);
            Assert.Empty(store.Users);
        }
    }

    [Fact]
    public async Task User_chosen_password_is_used_and_never_echoed_and_no_token_is_issued()
    {
        var (svc, store) = Build(Paid);
        var r = await svc.CompleteAsync(Form(password: "Secreto123"));

        Assert.Equal(200, r.StatusCode);
        var body = Json(r);
        Assert.True(body.GetProperty("success").GetBoolean());
        Assert.Equal("ana@x.com", body.GetProperty("username").GetString());
        Assert.Equal("Provider", body.GetProperty("userType").GetString());
        Assert.False(body.TryGetProperty("generatedPassword", out _));
        Assert.False(body.TryGetProperty("token", out _));
        var signUp = Assert.Single(store.SignUps);
        Assert.Equal("Secreto123", signUp.Password);
        Assert.Equal("cs_1", signUp.RegistrationSessionId);
        Assert.Equal("Provider", signUp.Role);
        Assert.Equal(1, store.ProfileCalls);
    }

    [Fact]
    public async Task Without_a_password_one_is_generated_and_returned_once()
    {
        var (svc, store) = Build(Paid);
        var body = Json(await svc.CompleteAsync(Form()));
        var generated = body.GetProperty("generatedPassword").GetString()!;
        Assert.True(CompleteRegistrationService.IsAcceptablePassword(generated));
        Assert.Equal(generated, store.SignUps.Single().Password);
    }

    [Fact]
    public async Task Same_session_again_is_a_replay_not_a_second_account()
    {
        var (svc, store) = Build(Paid);
        await svc.CompleteAsync(Form(password: "Secreto123"));
        var again = await svc.CompleteAsync(Form(password: "Secreto123"));
        var thrice = await svc.CompleteAsync(Form(password: "OtraClave999"));

        Assert.Equal(200, again.StatusCode);
        Assert.True(Json(again).GetProperty("replayed").GetBoolean());
        Assert.Equal(200, thrice.StatusCode);
        Assert.Single(store.Users);
        Assert.Single(store.SignUps);
        Assert.Equal(3, store.ProfileCalls); // each replay re-ensures the profile (409 = already there)
        Assert.False(Json(again).TryGetProperty("generatedPassword", out _));
    }

    [Fact]
    public async Task Profile_failure_answers_503_and_retrying_with_the_same_session_finishes_without_a_second_account()
    {
        var (svc, store) = Build(Paid);
        store.ProfilesDown = true;
        var first = await svc.CompleteAsync(Form(password: "Secreto123"));
        Assert.Equal(503, first.StatusCode);
        Assert.Single(store.Users);

        store.ProfilesDown = false;
        var retry = await svc.CompleteAsync(Form(password: "Secreto123"));
        Assert.Equal(200, retry.StatusCode);
        Assert.Single(store.Users);
    }

    [Theory]
    [InlineData("short1")]
    [InlineData("alllettersnodigit")]
    [InlineData("12345678901")]
    public async Task Weak_passwords_are_rejected(string pw)
    {
        var (svc, store) = Build(Paid);
        Assert.Equal(400, (await svc.CompleteAsync(Form(password: pw))).StatusCode);
        Assert.Empty(store.Users);
    }

    [Fact]
    public async Task Provider_without_company_name_is_rejected()
    {
        var (svc, store) = Build(Paid);
        Assert.Equal(400, (await svc.CompleteAsync(Form(company: " "))).StatusCode);
        Assert.Empty(store.Users);
    }

    [Fact]
    public async Task Taken_username_from_another_session_is_rejected()
    {
        var (svc, store) = Build(Paid);
        await svc.CompleteAsync(Form("cs_1", "Secreto123"));
        Assert.Equal(400, (await svc.CompleteAsync(Form("cs_2", "Secreto123"))).StatusCode);
        Assert.Single(store.Users);
    }
}

public class RegistrationRedirectTests
{
    private static readonly OsitoPolar.IAM.Service.Infrastructure.Security.RedirectUrlPolicy Policy = new(new[]
        { "https://proud-mud-036031810.6.azurestaticapps.net,http://localhost:5173,http://127.0.0.1:5173" });

    [Theory]
    [InlineData("https://proud-mud-036031810.6.azurestaticapps.net/sign-up/complete", true)]
    [InlineData("http://localhost:5173/sign-up?canceled=1", true)]
    [InlineData("http://127.0.0.1:5173/sign-up/complete", true)]
    [InlineData("https://evil.example.com/sign-up/complete", false)]
    [InlineData("https://proud-mud-036031810.6.azurestaticapps.net.evil.com/x", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("", false)]
    public void Redirect_urls_must_belong_to_the_allow_list(string url, bool allowed) =>
        Assert.Equal(allowed, Policy.IsAllowed(url));
}

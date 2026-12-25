using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Common.Api;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Json;

namespace Authentication.IntegrationTests;

public class TokenTests(TestProvider provider) : IClassFixture<TestProvider>
{
    private Dictionary<string, string?> Settings => TestApi.Settings(TestProvider.Issuer, provider.MetadataAddress);

    private Dictionary<string, string> BadTokens() => new()
    {
        ["wrong issuer"] = provider.Token(issuer: "http://localhost:8180/realms/other"),
        ["wrong audience"] = provider.Token(audience: "ecommerce-web"),
        ["no audience"] = provider.Token(audience: null),
        // The key ID is right, but the key is not.
        ["wrong signature"] = provider.Token(key: TestProvider.NewKey()),
        // More than the five minutes that clocks may differ.
        ["expired"] = provider.Token(expiresIn: TimeSpan.FromMinutes(-6)),
        ["no exp"] = provider.Token(withExpiry: false),
        ["alg none"] = provider.Token(signed: false)
    };

    [Fact]
    public async Task Valid_token_is_accepted_and_keeps_its_claim_names()
    {
        await using var api = await TestApi.StartAsync(Settings);

        using var response = await api.SendAsync("/signed-in", provider.Token("alice"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var claims = await response.Content.ReadAsStringAsync();
        claims.ShouldContain("\"sub\":[\"alice\"]");
        claims.ShouldContain("\"roles\":[\"customer\"]");
        (await api.GetAsync("/signed-in")).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("wrong issuer")]
    [InlineData("wrong audience")]
    [InlineData("no audience")]
    [InlineData("wrong signature")]
    [InlineData("expired")]
    [InlineData("no exp")]
    [InlineData("alg none")]
    public async Task Bad_token_is_refused_only_where_sign_in_is_required(string problem)
    {
        await using var api = await TestApi.StartAsync(Settings);
        var token = BadTokens()[problem];

        (await api.GetAsync("/signed-in", token)).ShouldBe(HttpStatusCode.Unauthorized);
        // The services have no rules yet, so they must still answer.
        (await api.GetAsync("/no-rule", token)).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Only_an_admin_passes_the_admin_policy()
    {
        await using var api = await TestApi.StartAsync(Settings);

        (await api.GetAsync("/admin")).ShouldBe(HttpStatusCode.Unauthorized);
        (await api.GetAsync("/admin", provider.Token(roles: ["customer"]))).ShouldBe(HttpStatusCode.Forbidden);
        (await api.GetAsync("/admin", provider.Token(roles: ["Admin"]))).ShouldBe(HttpStatusCode.Forbidden);
        (await api.GetAsync("/admin", provider.Token(roles: ["customer", "admin"]))).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Role_claim_name_comes_from_the_settings()
    {
        var settings = Settings;
        settings[ApiAuthentication.RoleClaimSetting] = "groups";
        await using var api = await TestApi.StartAsync(settings);

        (await api.GetAsync("/admin", provider.Token(roles: ["admin"]))).ShouldBe(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("alice", HttpStatusCode.OK)]
    [InlineData("Alice", HttpStatusCode.Forbidden)]
    [InlineData("alice ", HttpStatusCode.Forbidden)]
    [InlineData("bob", HttpStatusCode.Forbidden)]
    [InlineData("", HttpStatusCode.Forbidden)]
    [InlineData(null, HttpStatusCode.Forbidden)]
    public async Task Owner_must_match_sub_exactly(string? owner, HttpStatusCode expected)
    {
        await using var api = await TestApi.StartAsync(Settings);
        var path = owner is null ? "/owner" : $"/owner?name={Uri.EscapeDataString(owner)}";

        (await api.GetAsync(path, provider.Token("alice"))).ShouldBe(expected);
    }

    [Fact]
    public async Task Admin_passes_the_owner_check_of_another_user()
    {
        await using var api = await TestApi.StartAsync(Settings);

        (await api.GetAsync("/owner?name=alice", provider.Token("root", ["admin"]))).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Sign_in_by_default_closes_endpoints_without_a_rule()
    {
        await using var api = await TestApi.StartAsync(Settings, services => services.RequireSignInByDefault());

        (await api.GetAsync("/no-rule")).ShouldBe(HttpStatusCode.Unauthorized);
        (await api.GetAsync("/no-rule", provider.Token())).ShouldBe(HttpStatusCode.OK);
        (await api.GetAsync("/public")).ShouldBe(HttpStatusCode.OK);
        (await api.GetAsync(HealthEndpoints.LivePath)).ShouldBe(HttpStatusCode.OK);
        (await api.GetAsync(HealthEndpoints.ReadyPath)).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Provider_that_does_not_answer_refuses_the_token_and_nothing_else()
    {
        // This listener accepts the connection and never answers.
        using var silent = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        await using var api = await TestApi.StartAsync(TestApi.Settings(TestProvider.Issuer, $"http://{silent.LocalEndpoint}/metadata"));
        var watch = Stopwatch.StartNew();

        (await api.GetAsync("/no-rule", provider.Token())).ShouldBe(HttpStatusCode.OK);
        (await api.GetAsync("/signed-in", provider.Token())).ShouldBe(HttpStatusCode.Unauthorized);

        watch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Tokens_are_not_logged()
    {
        var logs = new LogCollector();
        await using var api = await TestApi.StartAsync(Settings, logs: logs);
        var tokens = BadTokens().Values.Append(provider.Token()).ToList();

        foreach (var token in tokens)
            await api.GetAsync("/signed-in", token);

        logs.Text.ShouldContain("Failed to validate the token");
        foreach (var part in tokens.SelectMany(token => token.Split('.').Skip(1)).Where(part => part.Length > 0))
            logs.Text.ShouldNotContain(part);
    }

    private sealed class LogCollector : ILogEventSink
    {
        private static readonly JsonFormatter Formatter = new(renderMessage: true);
        private readonly ConcurrentQueue<string> _events = new();

        public string Text => string.Join('\n', _events);

        public void Emit(LogEvent logEvent)
        {
            using var writer = new StringWriter();
            Formatter.Format(logEvent, writer);
            _events.Enqueue(writer.ToString());
        }
    }
}

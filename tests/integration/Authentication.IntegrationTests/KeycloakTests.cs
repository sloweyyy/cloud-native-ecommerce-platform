using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Authentication.IntegrationTests;

/// <summary>A real Keycloak with the local realm file, started as in docker-compose.</summary>
public class KeycloakTests : IAsyncLifetime
{
    private const string Issuer = "http://localhost:8180/realms/ecommerce";
    private const string Callback = "http://localhost:4200/auth/callback";
    private const string CustomerId = "11111111-1111-4111-8111-111111111111";
    private const string AdminId = "22222222-2222-4222-8222-222222222222";

    private readonly IContainer _keycloak = new ContainerBuilder("quay.io/keycloak/keycloak:26.8.4")
        .WithCommand("start-dev", "--import-realm")
        .WithEnvironment("KC_HOSTNAME", "http://localhost:8180")
        .WithEnvironment("KC_HOSTNAME_BACKCHANNEL_DYNAMIC", "true")
        .WithEnvironment("KC_HEALTH_ENABLED", "true")
        .WithResourceMapping(new FileInfo("realm/local.json"), new FileInfo("/opt/keycloak/data/import/ecommerce-realm.json"))
        .WithPortBinding(8080, true)
        .WithPortBinding(9000, true)
        .WithWaitStrategy(Wait.ForUnixContainer()
            .UntilHttpRequestIsSucceeded(request => request.ForPort(9000).ForPath("/health/ready")))
        .Build();

    // Cookies are handled by hand: Keycloak marks them as secure, also on localhost.
    private readonly HttpClient _client = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });

    // The services use this internal address, and the issuer stays the public address.
    private string Internal => $"http://{_keycloak.Hostname}:{_keycloak.GetMappedPublicPort(8080)}/realms/ecommerce";

    public Task InitializeAsync() => _keycloak.StartAsync();

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _keycloak.DisposeAsync();
    }

    [Fact]
    public async Task Tokens_follow_the_contract_and_the_api_accepts_them()
    {
        await using var api = await TestApi.StartAsync(TestApi.Settings(Issuer, $"{Internal}/.well-known/openid-configuration"));

        // The client of the scripts, for both users.
        var customer = await PasswordTokensAsync("ecommerce-scripts", "customer");
        ShouldFollowContract(customer, "ecommerce-scripts", CustomerId, "customer");
        (await api.GetAsync("/signed-in", customer.Access)).ShouldBe(HttpStatusCode.OK);
        (await api.GetAsync("/admin", customer.Access)).ShouldBe(HttpStatusCode.Forbidden);
        (await api.GetAsync($"/owner?name={CustomerId}", customer.Access)).ShouldBe(HttpStatusCode.OK);
        (await api.GetAsync($"/owner?name={AdminId}", customer.Access)).ShouldBe(HttpStatusCode.Forbidden);
        // The ID token is for the web app, not for the APIs.
        (await api.GetAsync("/signed-in", customer.Id)).ShouldBe(HttpStatusCode.Unauthorized);

        var admin = await PasswordTokensAsync("ecommerce-scripts", "admin");
        ShouldFollowContract(admin, "ecommerce-scripts", AdminId, "admin");
        (await api.GetAsync("/admin", admin.Access)).ShouldBe(HttpStatusCode.OK);

        // The client of the web app: no password grant, PKCE is required, one exact redirect address.
        (await TokenAsync(PasswordForm("ecommerce-web", "customer"))).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await AuthorizeAsync(Callback, challenge: null)).Headers.Location!.Query.ShouldContain("error=invalid_request");
        (await AuthorizeAsync("http://localhost:4200/", "x")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await AuthorizeAsync($"{Callback}/other", "x")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var web = await SignInAsync("customer");
        ShouldFollowContract(web, "ecommerce-web", CustomerId, "customer");
        (await api.GetAsync("/signed-in", web.Access)).ShouldBe(HttpStatusCode.OK);

        // Each refresh token works once.
        Dictionary<string, string> refresh = new()
        {
            ["grant_type"] = "refresh_token", ["client_id"] = "ecommerce-web", ["refresh_token"] = web.Refresh
        };
        var (status, body) = await TokenAsync(refresh);
        status.ShouldBe(HttpStatusCode.OK);
        body.GetProperty("refresh_token").GetString().ShouldNotBe(web.Refresh);
        (await TokenAsync(refresh)).Status.ShouldBe(HttpStatusCode.BadRequest);
    }

    private static void ShouldFollowContract(Tokens tokens, string client, string subject, string role)
    {
        var access = new JsonWebToken(tokens.Access);
        access.Issuer.ShouldBe(Issuer);
        access.Audiences.ShouldBe(["ecommerce-api"]);
        var id = new JsonWebToken(tokens.Id);
        id.Audiences.ShouldBe([client]);
        foreach (var token in new[] { access, id })
        {
            token.Subject.ShouldBe(subject);
            token.GetPayloadValue<string[]>("roles").ShouldBe([role]);
        }
    }

    /// <summary>Signs in as a browser does: login page, form, code, and then the tokens.</summary>
    private async Task<Tokens> SignInAsync(string user)
    {
        var verifier = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(48));
        var challenge = Base64UrlEncoder.Encode(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(verifier)));
        using var page = await AuthorizeAsync(Callback, challenge);
        var action = WebUtility.HtmlDecode(Regex.Match(await page.Content.ReadAsStringAsync(), "action=\"([^\"]+)\"").Groups[1].Value);

        // The form uses the public address. The test reaches Keycloak on another port.
        using var form = new HttpRequestMessage(HttpMethod.Post, action.Replace(Issuer, Internal));
        form.Headers.Add("Cookie", page.Headers.GetValues("Set-Cookie").Select(cookie => cookie.Split(';')[0]));
        form.Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["username"] = user, ["password"] = $"{user}-local-only" });
        using var redirect = await _client.SendAsync(form);
        redirect.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        redirect.Headers.Location!.GetLeftPart(UriPartial.Path).ShouldBe(Callback);

        var (status, body) = await TokenAsync(new()
        {
            ["grant_type"] = "authorization_code", ["client_id"] = "ecommerce-web", ["redirect_uri"] = Callback,
            ["code_verifier"] = verifier, ["code"] = Regex.Match(redirect.Headers.Location.Query, "[?&]code=([^&]+)").Groups[1].Value
        });
        status.ShouldBe(HttpStatusCode.OK);
        return Read(body);
    }

    private Task<HttpResponseMessage> AuthorizeAsync(string redirectUri, string? challenge) =>
        _client.GetAsync($"{Internal}/protocol/openid-connect/auth?client_id=ecommerce-web&response_type=code" +
                         $"&scope=openid%20profile%20email&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
                         (challenge is null ? "" : $"&code_challenge_method=S256&code_challenge={challenge.PadRight(43, 'x')}"));

    private async Task<Tokens> PasswordTokensAsync(string client, string user)
    {
        var (status, body) = await TokenAsync(PasswordForm(client, user));
        status.ShouldBe(HttpStatusCode.OK);
        return Read(body);
    }

    private static Dictionary<string, string> PasswordForm(string client, string user) => new()
    {
        ["grant_type"] = "password", ["client_id"] = client, ["scope"] = "openid profile email",
        ["username"] = user, ["password"] = $"{user}-local-only"
    };

    private async Task<(HttpStatusCode Status, JsonElement Body)> TokenAsync(Dictionary<string, string> form)
    {
        using var response = await _client.PostAsync($"{Internal}/protocol/openid-connect/token", new FormUrlEncodedContent(form));
        return (response.StatusCode, await response.Content.ReadFromJsonAsync<JsonElement>());
    }

    private static Tokens Read(JsonElement body) => new(body.GetProperty("access_token").GetString()!,
        body.GetProperty("id_token").GetString()!, body.GetProperty("refresh_token").GetString()!);

    private sealed record Tokens(string Access, string Id, string Refresh);
}

public class RealmFileTests
{
    [Fact]
    public void Base_realm_is_the_local_realm_without_users_and_password_grant()
    {
        var expected = JsonNode.Parse(File.ReadAllText("realm/local.json"))!.AsObject();
        expected.Remove("users").ShouldBeTrue();
        RemoveScriptClient(expected["clients"]!.AsArray(), "clientId");
        RemoveScriptClient(expected["clientScopeMappings"]!["ecommerce-api"]!.AsArray(), "client");

        var actual = File.ReadAllText("realm/base.json");

        JsonNode.DeepEquals(JsonNode.Parse(actual), expected).ShouldBeTrue("Change both realm files in the same way.");
        actual.ShouldNotContain("\"directAccessGrantsEnabled\": true");
        actual.ShouldNotContain("credentials");
    }

    private static void RemoveScriptClient(JsonArray items, string key) =>
        items.Remove(items.Single(item => item![key]!.GetValue<string>() == "ecommerce-scripts")).ShouldBeTrue();
}

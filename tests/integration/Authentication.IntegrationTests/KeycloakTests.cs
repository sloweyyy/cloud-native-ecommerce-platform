using System.Net;
using System.Text.Json.Nodes;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Authentication.IntegrationTests;

/// <summary>A real Keycloak with the local realm file.</summary>
[Collection(LocalKeycloakCollection.Name)]
public class KeycloakTests(LocalKeycloak keycloak) : IDisposable
{
    private const string Issuer = KeycloakServer.Issuer;
    private const string Callback = Browser.Callback;
    private const string CustomerId = "11111111-1111-4111-8111-111111111111";
    private const string AdminId = "22222222-2222-4222-8222-222222222222";

    private readonly Browser _browser = keycloak.OpenBrowser();

    public void Dispose() => _browser.Dispose();

    [Fact]
    public async Task Tokens_follow_the_contract_and_the_api_accepts_them()
    {
        await using var api = await TestApi.StartAsync(TestApi.Settings(Issuer, $"{keycloak.Internal}/.well-known/openid-configuration"));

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
        (await _browser.TokenAsync(PasswordForm("ecommerce-web", "customer"))).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await _browser.AuthorizeAsync(Callback, challenge: null)).Headers.Location!.Query.ShouldContain("error=invalid_request");
        (await _browser.AuthorizeAsync("http://localhost:4200/", "x")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await _browser.AuthorizeAsync($"{Callback}/other", "x")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var web = await _browser.SignInAsync("customer", "customer-local-only");
        ShouldFollowContract(web, "ecommerce-web", CustomerId, "customer");
        (await api.GetAsync("/signed-in", web.Access)).ShouldBe(HttpStatusCode.OK);

        // Each refresh token works once.
        Dictionary<string, string> refresh = new()
        {
            ["grant_type"] = "refresh_token", ["client_id"] = "ecommerce-web", ["refresh_token"] = web.Refresh
        };
        var (status, body) = await _browser.TokenAsync(refresh);
        status.ShouldBe(HttpStatusCode.OK);
        body.GetProperty("refresh_token").GetString().ShouldNotBe(web.Refresh);
        (await _browser.TokenAsync(refresh)).Status.ShouldBe(HttpStatusCode.BadRequest);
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

    private async Task<Tokens> PasswordTokensAsync(string client, string user)
    {
        var (status, body) = await _browser.TokenAsync(PasswordForm(client, user));
        status.ShouldBe(HttpStatusCode.OK);
        return Tokens.Read(body);
    }

    private static Dictionary<string, string> PasswordForm(string client, string user) =>
        Browser.PasswordForm(client, user, $"{user}-local-only");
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
        // Only an operator can turn the check of the email address off.
        actual.ShouldContain("\"verifyEmail\": \"${REALM_VERIFY_EMAIL:true}\"");
    }

    private static void RemoveScriptClient(JsonArray items, string key) =>
        items.Remove(items.Single(item => item![key]!.GetValue<string>() == "ecommerce-scripts")).ShouldBeTrue();
}

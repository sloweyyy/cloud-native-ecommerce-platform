using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Authentication.IntegrationTests;

/// <summary>A visitor makes an account in a real Keycloak. The account is a customer and nothing more.</summary>
[Collection(LocalKeycloakCollection.Name)]
public class SignUpTests(LocalKeycloak keycloak)
{
    private static readonly string Password = $"{Guid.NewGuid():N}";
    private const string CustomerId = "11111111-1111-4111-8111-111111111111";
    private const string AccountConsole = $"{KeycloakServer.Issuer}/account/";
    private const string AccountApi = AccountConsole;

    private static string NewName() => $"new-{Guid.NewGuid():N}"[..16];

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // The web app can open the page directly.
    public async Task New_account_is_a_customer_and_nothing_more(bool direct)
    {
        using var browser = keycloak.OpenBrowser();
        var user = NewName();

        var tokens = await browser.TokensAsync(await browser.SignUpAsync(user, Password, $"{user}@example.com", direct: direct));

        await ShouldBeOnlyCustomerAsync(tokens);
        await using var api = await StartApiAsync();
        (await api.GetAsync("/signed-in", tokens.Access)).ShouldBe(HttpStatusCode.OK);
        (await api.GetAsync("/admin", tokens.Access)).ShouldBe(HttpStatusCode.Forbidden);
        (await api.GetAsync($"/owner?name={SubjectOf(tokens)}", tokens.Access)).ShouldBe(HttpStatusCode.OK);
        (await api.GetAsync($"/owner?name={CustomerId}", tokens.Access)).ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Extra_form_fields_change_nothing()
    {
        Dictionary<string, string> extra = [];
        foreach (var prefix in new[] { "", "attributes.", "user.attributes." })
        {
            foreach (var name in new[] { "roles", "realmRoles", "clientRoles", "role", "groups", "aud", "enabled", "emailVerified" })
                extra[prefix + name] = name == "emailVerified" ? "true" : "admin";
            foreach (var name in new[] { "sub", "id" })
                extra[prefix + name] = CustomerId;
        }

        using var browser = keycloak.OpenBrowser();
        var user = NewName();

        var tokens = await browser.TokensAsync(await browser.SignUpAsync(user, Password, $"{user}@example.com", extra));

        await ShouldBeOnlyCustomerAsync(tokens);
    }

    [Fact]
    public async Task User_name_that_is_the_id_of_another_customer_gives_no_access()
    {
        using var browser = keycloak.OpenBrowser();

        var tokens = await browser.TokensAsync(await browser.SignUpAsync(CustomerId, Password, $"{NewName()}@example.com"));

        await ShouldBeOnlyCustomerAsync(tokens);
        await using var api = await StartApiAsync();
        (await api.GetAsync($"/owner?name={CustomerId}", tokens.Access)).ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Account_console_and_its_api_cannot_add_a_role_or_change_the_token()
    {
        using var browser = keycloak.OpenBrowser();
        var user = NewName();
        var before = await browser.TokensAsync(await browser.SignUpAsync(user, Password, $"{user}@example.com"));
        // The same session, so the account console needs no second sign-in.
        var account = await browser.TokensAsync(await browser.OpenAsync("account-console", AccountConsole), "account-console", AccountConsole);
        using var profilePage = await browser.SendAsync(HttpMethod.Get, AccountApi, token: account.Access);
        profilePage.StatusCode.ShouldBe(HttpStatusCode.OK);
        var profile = (await profilePage.Content.ReadFromJsonAsync<JsonObject>())!;
        profile.Remove("userProfileMetadata");

        (string Field, JsonNode Value)[] changes =
        [
            ("attributes", new JsonObject
            {
                ["roles"] = new JsonArray("admin"), ["aud"] = new JsonArray("other"), ["sub"] = new JsonArray(CustomerId)
            }),
            ("id", CustomerId), ("emailVerified", true), ("username", "other-name"),
            ("roles", new JsonArray("admin")), ("realmRoles", new JsonArray("admin")), ("groups", new JsonArray("admin")),
            ("clientRoles", new JsonObject { ["ecommerce-api"] = new JsonArray("admin") })
        ];
        foreach (var (field, value) in changes)
        {
            var body = profile.DeepClone().AsObject();
            body[field] = value;
            // Keycloak refuses some of these and ignores the others. Only the result matters.
            using var answer = await browser.SendAsync(HttpMethod.Post, AccountApi, JsonContent.Create(body), account.Access);
            ((int)answer.StatusCode).ShouldBeInRange(200, 499, field);
        }

        // One change that is allowed, so that the calls above did reach the account.
        profile["firstName"] = "Changed";
        using (var allowed = await browser.SendAsync(HttpMethod.Post, AccountApi, JsonContent.Create(profile), account.Access))
            allowed.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var second = keycloak.OpenBrowser();
        var after = await second.SignInAsync(user, Password);
        SubjectOf(after).ShouldBe(SubjectOf(before));
        await ShouldBeOnlyCustomerAsync(after);
        new JsonWebToken(after.Id).GetPayloadValue<string>("given_name").ShouldBe("Changed");
        (await keycloak.AsOperatorAsync($"/users/{CustomerId}")).GetProperty("firstName").GetString().ShouldBe("Customer");

        // The token of the account console is not for the shop.
        await using var api = await StartApiAsync();
        (await api.GetAsync("/signed-in", account.Access)).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task New_customer_cannot_use_the_admin_api_or_register_a_client()
    {
        using var browser = keycloak.OpenBrowser();
        var user = NewName();
        var web = await browser.TokensAsync(await browser.SignUpAsync(user, Password, $"{user}@example.com"));
        // This built-in client gives a token that the admin API reads.
        var (status, body) = await browser.TokenAsync(Browser.PasswordForm("admin-cli", user, Password));
        status.ShouldBe(HttpStatusCode.OK);
        var cli = body.GetProperty("access_token").GetString()!;
        var api = (await keycloak.AsOperatorAsync("/clients?clientId=ecommerce-api"))[0].GetProperty("id").GetString();
        var admin = $"{KeycloakServer.PublicAddress}/admin/realms/ecommerce";
        var self = $"{admin}/users/{SubjectOf(web)}";

        (HttpMethod Method, string Address, object? Body)[] calls =
        [
            (HttpMethod.Get, $"{admin}/users", null),
            (HttpMethod.Get, $"{self}/role-mappings", null),
            (HttpMethod.Put, self, new { attributes = new { roles = new[] { "admin" } } }),
            (HttpMethod.Post, $"{self}/role-mappings/clients/{api}", new[] { new { name = "admin" } }),
            (HttpMethod.Post, $"{admin}/clients", new { clientId = "other" }),
            (HttpMethod.Put, admin, new { registrationAllowed = false })
        ];
        foreach (var (method, address, content) in calls)
        {
            (await StatusAsync(method, address, content, cli)).ShouldBe(HttpStatusCode.Forbidden, $"{method} {address}");
            (await StatusAsync(method, address, content, web.Access)).ShouldBe(HttpStatusCode.Unauthorized, $"{method} {address}");
        }

        // A client of their own could put any claim in a token.
        var clients = $"{KeycloakServer.Issuer}/clients-registrations/default";
        foreach (var token in new[] { null, cli, web.Access })
            ((int)await StatusAsync(HttpMethod.Post, clients, new { clientId = "other" }, token)).ShouldBeInRange(401, 403);

        await ShouldBeOnlyCustomerAsync(web);
        await using var shop = await StartApiAsync();
        (await shop.GetAsync("/signed-in", cli)).ShouldBe(HttpStatusCode.Unauthorized);

        async Task<HttpStatusCode> StatusAsync(HttpMethod method, string address, object? content, string? token)
        {
            using var response = await browser.SendAsync(method, address, content is null ? null : JsonContent.Create(content), token);
            return response.StatusCode;
        }
    }

    [Theory]
    [InlineData("eleven-char", null)] // Shorter than 12.
    [InlineData("the-user-name", "the-user-name")]
    public async Task Weak_password_gives_no_account(string password, string? name)
    {
        using var browser = keycloak.OpenBrowser();
        var user = name ?? NewName();

        using var answer = await browser.SignUpAsync(user, password, $"{NewName()}@example.com");

        answer.StatusCode.ShouldBe(HttpStatusCode.OK, "The form is shown again.");
        (await answer.Content.ReadAsStringAsync()).ShouldContain("Invalid password");
        (await keycloak.AsOperatorAsync($"/users?exact=true&username={user}")).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Password_that_is_the_email_address_gives_no_sign_in()
    {
        using var browser = keycloak.OpenBrowser();
        var email = $"{NewName()}@example.com";

        // Keycloak makes the account, but asks for another password before it gives a code.
        using var answer = await browser.SignUpAsync(NewName(), email, email);

        answer.Headers.Location!.AbsoluteUri.ShouldContain("execution=UPDATE_PASSWORD");
    }

    [Theory]
    [InlineData("customer", null)]
    [InlineData(null, "customer@example.com")]
    public async Task Name_and_email_of_another_account_are_refused(string? user, string? email)
    {
        using var browser = keycloak.OpenBrowser();

        using var answer = await browser.SignUpAsync(user ?? NewName(), Password, email ?? $"{NewName()}@example.com");

        answer.StatusCode.ShouldBe(HttpStatusCode.OK, "The form is shown again.");
    }

    [Fact]
    public async Task Wrong_passwords_lock_the_account_for_a_while_and_no_other_account()
    {
        using var browser = keycloak.OpenBrowser();
        var user = NewName();
        var tokens = await browser.TokensAsync(await browser.SignUpAsync(user, Password, $"{user}@example.com"));
        const string scripts = "ecommerce-scripts";
        (await browser.TokenAsync(Browser.PasswordForm(scripts, user, Password))).Status.ShouldBe(HttpStatusCode.OK);

        for (var attempt = 0; attempt < 10; attempt++)
            (await browser.TokenAsync(Browser.PasswordForm(scripts, user, "a-wrong-password"))).Status.ShouldBe(HttpStatusCode.BadRequest);

        // Now also the right password is refused.
        (await browser.TokenAsync(Browser.PasswordForm(scripts, user, Password))).Status.ShouldBe(HttpStatusCode.BadRequest);
        var lockout = await keycloak.AsOperatorAsync($"/attack-detection/brute-force/users/{SubjectOf(tokens)}");
        lockout.GetProperty("disabled").GetBoolean().ShouldBeTrue();
        var end = DateTimeOffset.FromUnixTimeSeconds(lockout.GetProperty("failedLoginNotBefore").GetInt64());
        end.ShouldBeLessThan(DateTimeOffset.UtcNow.AddMinutes(16), "The lock ends without an operator.");
        (await browser.TokenAsync(Browser.PasswordForm(scripts, "customer", "customer-local-only"))).Status.ShouldBe(HttpStatusCode.OK);
    }

    private Task<TestApi> StartApiAsync() =>
        TestApi.StartAsync(TestApi.Settings(KeycloakServer.Issuer, $"{keycloak.Internal}/.well-known/openid-configuration"));

    private static string SubjectOf(Tokens tokens) => new JsonWebToken(tokens.Access).Subject;

    private async Task ShouldBeOnlyCustomerAsync(Tokens tokens)
    {
        var access = new JsonWebToken(tokens.Access);
        access.Audiences.ShouldBe(["ecommerce-api"]);
        access.Subject.ShouldNotBe(CustomerId);
        Guid.TryParse(access.Subject, out _).ShouldBeTrue();
        access.GetPayloadValue<bool>("email_verified").ShouldBeFalse();
        // Roles of Keycloak itself, such as realm-management, would be here.
        access.TryGetPayloadValue<JsonElement>("resource_access", out _).ShouldBeFalse();
        access.TryGetPayloadValue<JsonElement>("realm_access", out _).ShouldBeFalse();
        access.GetPayloadValue<string[]>("roles").ShouldBe(["customer"]);
        new JsonWebToken(tokens.Id).GetPayloadValue<string[]>("roles").ShouldBe(["customer"]);

        // The same in the database of Keycloak: every role of the account, also through other roles.
        var user = $"/users/{access.Subject}";
        (await NamesAsync($"{user}/role-mappings/realm/composite"))
            .ShouldBe(["default-roles-ecommerce", "offline_access", "uma_authorization"], ignoreOrder: true);
        foreach (var client in (await keycloak.AsOperatorAsync("/clients")).EnumerateArray())
        {
            string[] expected = client.GetProperty("clientId").GetString() switch
            {
                "ecommerce-api" => ["customer"],
                "account" => ["manage-account", "manage-account-links", "view-profile"],
                _ => []
            };
            (await NamesAsync($"{user}/role-mappings/clients/{client.GetProperty("id").GetString()}/composite"))
                .ShouldBe(expected, ignoreOrder: true, client.GetProperty("clientId").GetString());
        }

        (await keycloak.AsOperatorAsync($"{user}/groups")).GetArrayLength().ShouldBe(0);
        (await keycloak.AsOperatorAsync(user)).TryGetProperty("attributes", out _).ShouldBeFalse();
    }

    private async Task<string[]> NamesAsync(string path) =>
        (await keycloak.AsOperatorAsync(path)).EnumerateArray().Select(role => role.GetProperty("name").GetString()!).ToArray();
}

/// <summary>The realm file for other environments, without a mail server.</summary>
public sealed class SignUpWithEmailCheckTests() : KeycloakServer("realm/base.json", verifyEmail: "true")
{
    [Fact]
    public async Task New_account_gets_no_token_before_the_email_address_is_confirmed()
    {
        using var browser = OpenBrowser();

        using var answer = await browser.SignUpAsync("new-customer", "a-long-new-password", "new@example.com");

        answer.Headers.Location!.AbsoluteUri.ShouldContain("execution=VERIFY_EMAIL");
        using var again = await browser.OpenAsync();
        again.Headers.Location?.AbsoluteUri.ShouldNotStartWith(Browser.Callback);
        (await AsOperatorAsync("/users?username=new-customer"))[0].GetProperty("emailVerified").GetBoolean().ShouldBeFalse();
    }
}

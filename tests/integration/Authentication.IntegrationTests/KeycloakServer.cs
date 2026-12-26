using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.IdentityModel.Tokens;

namespace Authentication.IntegrationTests;

/// <summary>A real Keycloak with a realm file of this repository, started as in docker-compose.</summary>
public class KeycloakServer(string realmFile, string verifyEmail) : IAsyncLifetime
{
    public const string PublicAddress = "http://localhost:8180";
    public const string Issuer = $"{PublicAddress}/realms/ecommerce";

    private readonly IContainer _keycloak = new ContainerBuilder("quay.io/keycloak/keycloak:26.8.4")
        .WithCommand("start-dev", "--import-realm")
        .WithEnvironment("KC_HOSTNAME", PublicAddress)
        .WithEnvironment("KC_HOSTNAME_BACKCHANNEL_DYNAMIC", "true")
        .WithEnvironment("KC_HEALTH_ENABLED", "true")
        .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", "operator")
        .WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", "operator-of-this-test")
        .WithEnvironment("REALM_VERIFY_EMAIL", verifyEmail)
        .WithResourceMapping(new FileInfo(realmFile), new FileInfo("/opt/keycloak/data/import/ecommerce-realm.json"))
        .WithPortBinding(8080, true)
        .WithPortBinding(9000, true)
        .WithWaitStrategy(Wait.ForUnixContainer()
            .UntilHttpRequestIsSucceeded(request => request.ForPort(9000).ForPath("/health/ready")))
        .Build();

    public string Address => $"http://{_keycloak.Hostname}:{_keycloak.GetMappedPublicPort(8080)}";

    // The services use this internal address, and the issuer stays the public address.
    public string Internal => $"{Address}/realms/ecommerce";

    public Task InitializeAsync() => _keycloak.StartAsync();

    public Task DisposeAsync() => _keycloak.DisposeAsync().AsTask();

    public Browser OpenBrowser() => new(this);

    /// <summary>Reads or changes the realm as the operator of Keycloak.</summary>
    public async Task<JsonElement> AsOperatorAsync(string path)
    {
        using var browser = OpenBrowser();
        var (status, body) = await browser.TokenAsync(new()
        {
            ["grant_type"] = "password", ["client_id"] = "admin-cli",
            ["username"] = "operator", ["password"] = "operator-of-this-test"
        }, "master");
        status.ShouldBe(HttpStatusCode.OK);
        using var response = await browser.SendAsync(HttpMethod.Get, $"{PublicAddress}/admin/realms/ecommerce{path}",
            token: body.GetProperty("access_token").GetString());
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}

/// <summary>One Keycloak for all tests with the local realm file.</summary>
public sealed class LocalKeycloak() : KeycloakServer("realm/local.json", verifyEmail: "false");

[CollectionDefinition(Name)]
public sealed class LocalKeycloakCollection : ICollectionFixture<LocalKeycloak>
{
    public const string Name = "Local Keycloak";
}

/// <summary>
/// A browser with its own cookies. It uses the public addresses, but the test reaches Keycloak
/// on another port.
/// </summary>
public sealed class Browser(KeycloakServer keycloak) : IDisposable
{
    public const string Callback = "http://localhost:4200/auth/callback";

    // Cookies are handled by hand: Keycloak marks them as secure, also on localhost.
    private readonly HttpClient _client = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
    private readonly Dictionary<string, string> _cookies = [];
    private string _verifier = "";

    public void Dispose() => _client.Dispose();

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string address, HttpContent? content = null,
        string? token = null)
    {
        using var request = new HttpRequestMessage(method, address.Replace(KeycloakServer.PublicAddress, keycloak.Address));
        request.Content = content;
        request.Headers.Accept.ParseAdd("text/html, application/json;q=0.9");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Accept.Clear();
            request.Headers.Accept.ParseAdd("application/json");
        }
        else if (_cookies.Count > 0)
            request.Headers.Add("Cookie", string.Join("; ", _cookies.Select(cookie => $"{cookie.Key}={cookie.Value}")));

        var response = await _client.SendAsync(request);
        foreach (var cookie in response.Headers.TryGetValues("Set-Cookie", out var values) ? values : [])
        {
            var pair = cookie.Split(';')[0].Split('=', 2);
            _cookies[pair[0]] = pair[1];
        }

        return response;
    }

    public Task<HttpResponseMessage> AuthorizeAsync(string redirectUri, string? challenge, string client = "ecommerce-web",
        string more = "") => SendAsync(HttpMethod.Get, $"{KeycloakServer.Issuer}/protocol/openid-connect/auth?client_id={client}" +
        $"&response_type=code&scope=openid%20profile%20email&redirect_uri={Uri.EscapeDataString(redirectUri)}{more}" +
        (challenge is null ? "" : $"&code_challenge_method=S256&code_challenge={challenge.PadRight(43, 'x')}"));

    /// <summary>Opens the sign-in page of the web client. PKCE as in the web app.</summary>
    public async Task<HttpResponseMessage> OpenAsync(string client = "ecommerce-web", string redirectUri = Callback, string more = "")
    {
        _verifier = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(48));
        var challenge = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(_verifier)));
        var page = await AuthorizeAsync(redirectUri, challenge, client, more);
        while (page.StatusCode == HttpStatusCode.Redirect && page.Headers.Location!.AbsoluteUri.StartsWith(KeycloakServer.Issuer)
               && !page.Headers.Location.AbsoluteUri.StartsWith(redirectUri))
            page = await SendAsync(HttpMethod.Get, page.Headers.Location.AbsoluteUri);
        return page;
    }

    /// <summary>Sends the form of a page.</summary>
    public async Task<HttpResponseMessage> SubmitAsync(HttpResponseMessage page, Dictionary<string, string> fields)
    {
        var action = Regex.Match(await page.Content.ReadAsStringAsync(), "action=\"([^\"]+)\"").Groups[1].Value;
        action.ShouldNotBeEmpty("The page has no form.");
        return await SendAsync(HttpMethod.Post, WebUtility.HtmlDecode(action), new FormUrlEncodedContent(fields));
    }

    public async Task<Tokens> SignInAsync(string user, string password)
    {
        using var page = await OpenAsync();
        return await TokensAsync(await SubmitAsync(page, new() { ["username"] = user, ["password"] = password }));
    }

    /// <summary>
    /// Fills the sign-up form. The page is found as a visitor finds it: with the link on the
    /// sign-in page, or directly with prompt=create.
    /// </summary>
    public async Task<HttpResponseMessage> SignUpAsync(string user, string password, string email,
        Dictionary<string, string>? extra = null, bool direct = false)
    {
        var page = await OpenAsync(more: direct ? "&prompt=create" : "");
        if (!direct)
        {
            var link = Regex.Match(await page.Content.ReadAsStringAsync(), "href=\"([^\"]*/login-actions/registration[^\"]*)\"");
            link.Success.ShouldBeTrue("The sign-in page has no link to the sign-up page.");
            page = await SendAsync(HttpMethod.Get, new Uri(new Uri(KeycloakServer.Issuer),
                WebUtility.HtmlDecode(link.Groups[1].Value)).AbsoluteUri);
        }

        Dictionary<string, string> fields = new(extra ?? [])
        {
            ["username"] = user, ["email"] = email, ["firstName"] = "New", ["lastName"] = "Customer",
            ["password"] = password, ["password-confirm"] = password
        };
        return await SubmitAsync(page, fields);
    }

    /// <summary>Changes the code in the redirect into tokens.</summary>
    public async Task<Tokens> TokensAsync(HttpResponseMessage redirect, string client = "ecommerce-web", string redirectUri = Callback)
    {
        redirect.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        redirect.Headers.Location!.GetLeftPart(UriPartial.Path).ShouldBe(redirectUri);
        var (status, body) = await TokenAsync(new()
        {
            ["grant_type"] = "authorization_code", ["client_id"] = client, ["redirect_uri"] = redirectUri,
            ["code_verifier"] = _verifier, ["code"] = Regex.Match(redirect.Headers.Location.Query, "[?&]code=([^&]+)").Groups[1].Value
        });
        status.ShouldBe(HttpStatusCode.OK);
        return Tokens.Read(body);
    }

    public async Task<(HttpStatusCode Status, JsonElement Body)> TokenAsync(Dictionary<string, string> form, string realm = "ecommerce")
    {
        using var response = await SendAsync(HttpMethod.Post,
            $"{KeycloakServer.PublicAddress}/realms/{realm}/protocol/openid-connect/token", new FormUrlEncodedContent(form));
        return (response.StatusCode, await response.Content.ReadFromJsonAsync<JsonElement>());
    }

    public static Dictionary<string, string> PasswordForm(string client, string user, string password) => new()
    {
        ["grant_type"] = "password", ["client_id"] = client, ["scope"] = "openid profile email",
        ["username"] = user, ["password"] = password
    };
}

public sealed record Tokens(string Access, string Id, string Refresh)
{
    public static Tokens Read(JsonElement body) => new(body.GetProperty("access_token").GetString()!,
        body.GetProperty("id_token").GetString()!, body.GetProperty("refresh_token").GetString()!);
}

using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Authentication.IntegrationTests;

/// <summary>
/// A small OpenID Connect provider with a test signing key. As with the real setup, the issuer
/// is a public address, and the metadata comes from another address.
/// </summary>
public sealed class TestProvider : IAsyncLifetime
{
    public const string Issuer = "http://localhost:8180/realms/test";
    public const string Audience = "ecommerce-api";

    private readonly RsaSecurityKey _key = NewKey();
    private WebApplication _app = null!;

    public string MetadataAddress => $"{_app.Urls.Single()}/metadata";

    public static RsaSecurityKey NewKey() => new(RSA.Create(2048)) { KeyId = "test-key" };

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        _app = builder.Build();
        _app.MapGet("/metadata", () => Results.Json(new { issuer = Issuer, jwks_uri = $"{_app.Urls.Single()}/keys" }));
        _app.MapGet("/keys", () =>
        {
            var key = _key.Rsa.ExportParameters(false);
            return Results.Json(new
            {
                keys = new[]
                {
                    new
                    {
                        kty = "RSA", use = "sig", kid = _key.KeyId,
                        n = Base64UrlEncoder.Encode(key.Modulus), e = Base64UrlEncoder.Encode(key.Exponent)
                    }
                }
            });
        });
        await _app.StartAsync();
    }

    public async Task DisposeAsync() => await _app.DisposeAsync();

    public string Token(string subject = "alice", string[]? roles = null, string issuer = Issuer,
        string? audience = Audience, TimeSpan? expiresIn = null, bool withExpiry = true,
        SecurityKey? key = null, bool signed = true)
    {
        var expires = DateTime.UtcNow + (expiresIn ?? TimeSpan.FromMinutes(5));
        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Subject = new ClaimsIdentity([new Claim("sub", subject), .. (roles ?? ["customer"]).Select(role => new Claim("roles", role))]),
            IssuedAt = expires.AddHours(-1),
            NotBefore = expires.AddHours(-1),
            Expires = withExpiry ? expires : null,
            SigningCredentials = signed ? new SigningCredentials(key ?? _key, SecurityAlgorithms.RsaSha256) : null
        });
    }
}

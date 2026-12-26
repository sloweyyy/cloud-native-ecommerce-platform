using Common.Api;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Authentication.IntegrationTests;

public class StartupTests
{
    private const string Bearer = "Authentication:Schemes:Bearer";

    private static Dictionary<string, string?> Settings =>
        TestApi.Settings(TestProvider.Issuer, "http://127.0.0.1:1/metadata");

    [Theory]
    [InlineData("Authority", null, "Authority is missing")]
    [InlineData("Authority", "", "Authority is missing")]
    [InlineData("Authority", "${OIDC_AUTHORITY}", "Authority is missing")]
    [InlineData("ValidAudiences:0", null, "ValidAudiences is missing")]
    [InlineData("ValidAudiences:0", " ", "ValidAudiences is missing")]
    [InlineData("ValidateIssuer", "false", "ValidateIssuer must stay on")]
    [InlineData("ValidateAudience", "false", "ValidateAudience must stay on")]
    [InlineData("ValidateLifetime", "false", "ValidateLifetime must not be false")]
    [InlineData("RequireExpirationTime", "False", "RequireExpirationTime must not be false")]
    [InlineData("RequireSignedTokens", "false", "RequireSignedTokens must not be false")]
    [InlineData("ValidateIssuerSigningKey", "false", "ValidateIssuerSigningKey must not be false")]
    [InlineData("Authority", "https://login.example.com", "only when Authority is on localhost")]
    public async Task Bad_setting_stops_startup(string setting, string? value, string message)
    {
        var settings = Settings;
        settings[$"{Bearer}:{setting}"] = value;

        var error = await Should.ThrowAsync<OptionsValidationException>(() => TestApi.StartAsync(settings));

        error.Message.ShouldContain(message);
    }

    [Fact]
    public async Task Metadata_over_http_stops_startup_by_default()
    {
        var settings = Settings;
        settings.Remove($"{Bearer}:RequireHttpsMetadata");

        (await Should.ThrowAsync<InvalidOperationException>(() => TestApi.StartAsync(settings)))
            .Message.ShouldContain("must use HTTPS");
    }

    public static TheoryData<string, Action<TokenValidationParameters>> ChecksOff => new()
    {
        { "ValidateIssuer", token => token.ValidateIssuer = false },
        { "ValidateIssuer", token => token.IssuerValidator = (issuer, _, _) => issuer },
        { "ValidateAudience", token => token.ValidateAudience = false },
        { "ValidateAudience", token => token.AudienceValidator = (_, _, _) => true },
        { "ValidateLifetime", token => token.ValidateLifetime = false },
        { "ValidateLifetime", token => token.RequireExpirationTime = false },
        { "ValidateLifetime", token => token.ClockSkew = TimeSpan.FromDays(1) },
        { "RequireSignedTokens", token => token.RequireSignedTokens = false },
        { "RequireSignedTokens", token => token.SignatureValidator = (value, _) => new Microsoft.IdentityModel.JsonWebTokens.JsonWebToken(value) }
    };

    [Theory]
    [MemberData(nameof(ChecksOff), DisableDiscoveryEnumeration = true)]
    public async Task Check_that_code_turns_off_stops_startup(string check, Action<TokenValidationParameters> change)
    {
        var error = await Should.ThrowAsync<OptionsValidationException>(() => TestApi.StartAsync(Settings, services =>
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme,
                options => change(options.TokenValidationParameters))));

        error.Message.ShouldContain($"{check} must stay on");
    }

    // These start the real Program of each service. No database runs here, so the error also
    // shows that the check comes before the first database call.
    [Fact]
    public void Basket_does_not_start_without_the_settings() =>
        ShouldNotStart<Basket.API.Controllers.BasketController>();

    [Fact]
    public void Catalog_does_not_start_without_the_settings() =>
        ShouldNotStart<Catalog.API.Controllers.CatalogController>();

    [Fact]
    public void Ordering_does_not_start_without_the_settings() =>
        ShouldNotStart<Ordering.API.Controllers.OrderController>();

    [Fact]
    public void Discount_does_not_start_without_the_settings() =>
        ShouldNotStart<Discount.API.Services.DiscountService>();

    private static void ShouldNotStart<TService>() where TService : class
    {
        using var factory = new WebApplicationFactory<TService>().WithWebHostBuilder(builder =>
        {
            // The files have placeholders here that are not valid addresses.
            builder.UseSetting("ElasticConfiguration:Uri", "");
            builder.UseSetting("EventBusSettings:HostAddress", "amqp://localhost");
        });

        var error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain("Authority is missing");
        error.Message.ShouldContain("ValidAudiences is missing");
    }
}

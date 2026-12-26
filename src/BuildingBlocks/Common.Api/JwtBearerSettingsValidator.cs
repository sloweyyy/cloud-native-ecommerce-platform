using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Common.Api;

/// <summary>
/// Refuses sign-in settings that are missing or that turn a check off. It looks at the final
/// options, so it also finds a change that was made in code.
/// </summary>
internal sealed class JwtBearerSettingsValidator(IConfiguration configuration) : IValidateOptions<JwtBearerOptions>
{
    // ASP.NET Core does not read these settings. Refuse them, so nobody believes that they work.
    private static readonly string[] IgnoredSettings =
    [
        nameof(TokenValidationParameters.ValidateLifetime),
        nameof(TokenValidationParameters.ValidateIssuerSigningKey),
        nameof(TokenValidationParameters.RequireSignedTokens),
        nameof(TokenValidationParameters.RequireExpirationTime),
        nameof(TokenValidationParameters.RequireAudience)
    ];

    public ValidateOptionsResult Validate(string? name, JwtBearerOptions options)
    {
        var section = $"Authentication:Schemes:{name}";
        var token = options.TokenValidationParameters;
        var errors = new List<string>();

        void Check(bool valid, string message)
        {
            if (!valid) errors.Add($"{section}:{message}");
        }

        var hasAuthority = Uri.TryCreate(options.Authority, UriKind.Absolute, out var authority)
                           && authority.Scheme is "http" or "https";
        Check(hasAuthority, "Authority is missing or is not a web address.");
        Check((token.ValidAudiences ?? []).Append(token.ValidAudience).Any(audience => !string.IsNullOrWhiteSpace(audience)),
            "ValidAudiences is missing.");
        Check(options.RequireHttpsMetadata || (hasAuthority && authority!.IsLoopback),
            "RequireHttpsMetadata can be false only when Authority is on localhost.");

        Check(token.ValidateIssuer && token.IssuerValidator is null && token.IssuerValidatorUsingConfiguration is null,
            "ValidateIssuer must stay on.");
        Check(token.ValidateAudience && token.RequireAudience && token.AudienceValidator is null,
            "ValidateAudience must stay on.");
        Check(token.ValidateLifetime && token.RequireExpirationTime && token.LifetimeValidator is null
              && token.ClockSkew <= TokenValidationParameters.DefaultClockSkew,
            "ValidateLifetime must stay on.");
        Check(token.RequireSignedTokens && token.SignatureValidator is null
              && token.SignatureValidatorUsingConfiguration is null,
            "RequireSignedTokens must stay on.");

        foreach (var setting in IgnoredSettings)
            Check(!string.Equals(configuration[$"{section}:{setting}"], "false", StringComparison.OrdinalIgnoreCase),
                $"{setting} must not be false.");

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}

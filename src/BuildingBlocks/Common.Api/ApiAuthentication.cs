using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Common.Api;

/// <summary>
/// Sign-in with access tokens of any OpenID Connect provider. The settings are in
/// <c>Authentication:Schemes:Bearer</c>. There is no setting that turns the checks off.
/// </summary>
public static class ApiAuthentication
{
    /// <summary>Policy for actions that only an admin may do.</summary>
    public const string AdminPolicy = "Admin";

    /// <summary>The claim that identifies the owner of a basket or an order.</summary>
    public const string OwnerClaim = "sub";

    public const string AdminRole = "admin";

    /// <summary>Name of the setting with the claim that holds the roles.</summary>
    public const string RoleClaimSetting = "Authentication:RoleClaim";

    private const string OwnerPolicy = "Owner";

    /// <summary>
    /// Adds the token checks and the policies. This alone rejects no request: an endpoint must
    /// ask for a policy, or the service must call <see cref="RequireSignInByDefault"/>.
    /// </summary>
    public static IServiceCollection AddApiAuthentication(this IServiceCollection services)
    {
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddSingleton<IValidateOptions<JwtBearerOptions>, JwtBearerSettingsValidator>();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IConfiguration>((options, configuration) =>
            {
                // Keep the claim names of the token, such as "sub".
                options.MapInboundClaims = false;
                var roleClaim = configuration[RoleClaimSetting];
                options.TokenValidationParameters.RoleClaimType =
                    string.IsNullOrWhiteSpace(roleClaim) ? "roles" : roleClaim;
                // A request with a token must not wait a minute when the provider does not answer.
                options.BackchannelTimeout = TimeSpan.FromSeconds(5);
            })
            .ValidateOnStart();

        services.AddSingleton<IAuthorizationHandler, OwnerHandler>();
        services.AddAuthorizationBuilder()
            .AddPolicy(AdminPolicy, policy => policy.RequireAuthenticatedUser().RequireRole(AdminRole))
            .AddPolicy(OwnerPolicy, policy => policy.RequireAuthenticatedUser().AddRequirements(new OwnerRequirement()));
        return services;
    }

    /// <summary>
    /// Every endpoint without its own rule requires sign-in. Public endpoints need
    /// <c>[AllowAnonymous]</c>. A service calls this in the change that enforces sign-in.
    /// </summary>
    public static IServiceCollection RequireSignInByDefault(this IServiceCollection services) =>
        services.Configure<AuthorizationOptions>(options => options.FallbackPolicy = options.DefaultPolicy);

    /// <summary>
    /// Stops the process when the sign-in settings are missing or unsafe. Call it before the
    /// service changes its database. The host makes the same check when it starts.
    /// </summary>
    public static void CheckApiAuthentication(this IHost host)
    {
        try
        {
            host.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
                .Get(JwtBearerDefaults.AuthenticationScheme);
        }
        catch (Exception exception) when (Environment.ProcessId == 1)
        {
            // In a container the service is process 1. There, .NET does not end after an unhandled
            // exception: it keeps running and uses a full CPU core. So end the process here.
            Console.Error.WriteLine($"The service does not start. {exception.Message}");
            Environment.Exit(1);
        }
    }

    /// <summary>The <c>sub</c> claim of the caller, or null.</summary>
    public static string? OwnerId(this ClaimsPrincipal user) => user.FindFirstValue(OwnerClaim);

    /// <summary>
    /// True when the caller is the owner or an admin. The name must match the <c>sub</c> claim
    /// exactly. Return 403 when it is false.
    /// </summary>
    public static async Task<bool> IsOwnerOrAdminAsync(this IAuthorizationService authorization,
        ClaimsPrincipal user, string? owner) =>
        (await authorization.AuthorizeAsync(user, owner, OwnerPolicy)).Succeeded;

    private sealed class OwnerRequirement : IAuthorizationRequirement;

    private sealed class OwnerHandler : AuthorizationHandler<OwnerRequirement, string>
    {
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context,
            OwnerRequirement requirement, string owner)
        {
            if (context.User.IsInRole(AdminRole) ||
                (owner.Length > 0 && string.Equals(context.User.OwnerId(), owner, StringComparison.Ordinal)))
                context.Succeed(requirement);
            return Task.CompletedTask;
        }
    }
}

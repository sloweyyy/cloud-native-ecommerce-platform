using System.Security.Claims;
using Common.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace Tests.Shared;

/// <summary>
/// Access rules for a test host, with one caller that is already signed in. The tests for tokens
/// and rules are in Authentication.IntegrationTests.
/// </summary>
public static class SignedInCaller
{
    public static void AddSignedInCaller(this WebApplicationBuilder builder)
    {
        builder.WebHost.UseSetting("Authentication:Schemes:Bearer:Authority", "https://login.example.com");
        builder.WebHost.UseSetting("Authentication:Schemes:Bearer:ValidAudiences:0", "test");
        builder.Services.AddApiAuthentication();
        builder.Services.RequireSignInByDefault();
    }

    public static void UseSignedInCaller(this WebApplication app, string subject, string role)
    {
        app.UseAuthentication();
        app.Use((context, next) =>
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ApiAuthentication.OwnerClaim, subject), new Claim("roles", role)], "test", "name", "roles"));
            return next();
        });
        app.UseAuthorization();
    }
}

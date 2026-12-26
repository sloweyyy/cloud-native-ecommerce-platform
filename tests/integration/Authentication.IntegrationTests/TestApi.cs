using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using Common.Api;
using Common.Logging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Core;

namespace Authentication.IntegrationTests;

/// <summary>A small API that uses the shared sign-in setup, with one endpoint for each rule.</summary>
public sealed class TestApi : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly HttpClient _client;

    private TestApi(WebApplication app)
    {
        _app = app;
        _client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
    }

    public static Dictionary<string, string?> Settings(string authority, string metadataAddress) => new()
    {
        // The appsettings.json of a service is in the output folder and has a placeholder here.
        ["ElasticConfiguration:Uri"] = "",
        ["Authentication:Schemes:Bearer:Authority"] = authority,
        ["Authentication:Schemes:Bearer:ValidIssuer"] = authority,
        ["Authentication:Schemes:Bearer:MetadataAddress"] = metadataAddress,
        ["Authentication:Schemes:Bearer:RequireHttpsMetadata"] = "false",
        ["Authentication:Schemes:Bearer:ValidAudiences:0"] = TestProvider.Audience
    };

    public static async Task<TestApi> StartAsync(Dictionary<string, string?> settings,
        Action<IServiceCollection>? configure = null, ILogEventSink? logs = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(settings);
        if (logs is not null)
        {
            // The logger of the services, but with all levels.
            builder.Host.UseSerilog((context, configuration) =>
            {
                Logging.ConfigureLogger(context, configuration);
                configuration.MinimumLevel.Verbose()
                    .MinimumLevel.Override("Microsoft.AspNetCore", Serilog.Events.LogEventLevel.Verbose)
                    .WriteTo.Sink(logs);
            });
        }

        builder.Services.AddHealthChecks();
        builder.Services.AddApiAuthentication();
        configure?.Invoke(builder.Services);

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/no-rule", () => "ok");
        app.MapGet("/public", () => "ok").AllowAnonymous();
        app.MapGet("/signed-in", (ClaimsPrincipal user) => Results.Json(user.Claims
            .GroupBy(claim => claim.Type).ToDictionary(group => group.Key, group => group.Select(claim => claim.Value))))
            .RequireAuthorization();
        app.MapGet("/admin", () => "ok").RequireAuthorization(ApiAuthentication.AdminPolicy);
        app.MapGet("/owner", async (string? name, ClaimsPrincipal user, IAuthorizationService authorization) =>
            await authorization.IsOwnerOrAdminAsync(user, name) ? Results.Ok() : Results.Forbid()).RequireAuthorization();
        app.MapHealthEndpoints();
        try
        {
            await app.StartAsync();
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }

        return new TestApi(app);
    }

    public async Task<HttpStatusCode> GetAsync(string path, string? token = null)
    {
        using var response = await SendAsync(path, token);
        return response.StatusCode;
    }

    public async Task<HttpResponseMessage> SendAsync(string path, string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(request);
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }
}

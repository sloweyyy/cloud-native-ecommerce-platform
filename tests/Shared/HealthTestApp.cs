using System.Diagnostics;
using System.Net;
using Common.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Tests.Shared;

/// <summary>A small web app on a free local port that serves only the health endpoints.</summary>
public sealed class HealthTestApp : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly HttpClient _client;

    private HealthTestApp(WebApplication app)
    {
        _app = app;
        _client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
    }

    public static async Task<HealthTestApp> StartAsync(Action<IServiceCollection> configure)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        configure(builder.Services);
        var app = builder.Build();
        app.MapHealthEndpoints();
        await app.StartAsync();
        return new HealthTestApp(app);
    }

    public Task<HttpStatusCode> GetAsync(string path) => StatusAsync(path);

    public Task<HttpStatusCode> LiveAsync() => StatusAsync(HealthEndpoints.LivePath);

    public Task<HttpStatusCode> ReadyAsync() => StatusAsync(HealthEndpoints.ReadyPath);

    public Task<string> ReadyBodyAsync() => BodyAsync(HealthEndpoints.ReadyPath);

    /// <summary>Polls, because a client library needs some time to connect again.</summary>
    public async Task<HttpStatusCode> WaitForReadyAsync(HttpStatusCode expected)
    {
        var watch = Stopwatch.StartNew();
        var status = await ReadyAsync();
        while (status != expected && watch.Elapsed < TimeSpan.FromSeconds(90))
        {
            await Task.Delay(500);
            status = await ReadyAsync();
        }

        return status;
    }

    private async Task<HttpStatusCode> StatusAsync(string path)
    {
        using var response = await _client.GetAsync(path);
        return response.StatusCode;
    }

    private async Task<string> BodyAsync(string path)
    {
        using var response = await _client.GetAsync(path);
        return await response.Content.ReadAsStringAsync();
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }
}

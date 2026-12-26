using System.Net;
using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text;
using Asp.Versioning;
using MassTransit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Authentication.IntegrationTests;

/// <summary>
/// The real Program of a service with the test provider and the in-memory message bus. All log
/// levels are collected.
/// </summary>
public sealed class ServiceHost<TService>(TestProvider provider, Dictionary<string, string> settings,
    Action<IServiceCollection>? configure = null, string environment = "Development")
    : WebApplicationFactory<TService> where TService : class
{
    public LogCollector Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        foreach (var (name, value) in TestApi.Settings(TestProvider.Issuer, provider.MetadataAddress))
            builder.UseSetting(name, value);
        builder.UseSetting("EventBusSettings:HostAddress", "amqp://localhost");
        foreach (var (name, value) in settings)
            builder.UseSetting(name, value);
        builder.ConfigureTestServices(services =>
        {
            services.AddMassTransitTestHarness();
            services.AddSingleton<ILoggerFactory>(_ => LoggerFactory.Create(logging =>
                logging.SetMinimumLevel(LogLevel.Trace).AddProvider(Logs)));
            configure?.Invoke(services);
        });
    }

    /// <summary>
    /// All endpoints that the service has, such as "GET /api/v1/Order/{userName}". An endpoint
    /// with several versions or methods gives several entries.
    /// </summary>
    public IReadOnlyList<string> Endpoints() => Services.GetServices<EndpointDataSource>()
        .SelectMany(source => source.Endpoints)
        .OfType<RouteEndpoint>()
        .SelectMany(endpoint =>
        {
            var path = "/" + endpoint.RoutePattern.RawText!.TrimStart('/');
            var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["ANY"];
            var versions = endpoint.Metadata.GetMetadata<ApiVersionMetadata>()?
                .Map(ApiVersionMapping.Explicit | ApiVersionMapping.Implicit).DeclaredApiVersions
                // "?" is not in a table, so an endpoint for all versions fails the test.
                .Select(version => version.ToString()).DefaultIfEmpty("?")
                // Ordering has no version data: the same endpoint answers for each version number.
                ?? ["1"];
            return from method in methods
                from version in versions
                select $"{method} {path.Replace("{version:apiVersion}", version)}";
        })
        .Distinct().Order(StringComparer.Ordinal).ToList();

    public async Task<HttpResponseMessage> SendAsync(string method, string path, string? token, string? json = null) =>
        await SendAsync(method, path, token,
            json is null ? null : new StringContent(json, Encoding.UTF8, "application/json"));

    public async Task<HttpResponseMessage> SendAsync(string method, string path, string? token, HttpContent? content)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = content;
        return await CreateClient().SendAsync(request);
    }

    public async Task<HttpStatusCode> StatusAsync(string method, string path, string? token, string? json = null)
    {
        using var response = await SendAsync(method, path, token, json);
        return response.StatusCode;
    }
}

public sealed class LogCollector : ILoggerProvider
{
    private readonly ConcurrentQueue<string> _lines = new();

    public string Text => string.Join('\n', _lines);

    public ILogger CreateLogger(string categoryName) => new Logger(_lines, categoryName);

    public void Dispose()
    {
    }

    private sealed class Logger(ConcurrentQueue<string> lines, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            lines.Enqueue($"{logLevel} {category}: {formatter(state, exception)} {exception}");
    }
}

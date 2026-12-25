using System.Net;
using Basket.API.Extensions;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.Extensions.DependencyInjection;
using Tests.Shared;

namespace Basket.IntegrationTests;

/// <summary>One Redis container for the test class.</summary>
public sealed class RedisFixture : IAsyncLifetime
{
    public IContainer Container { get; } = new ContainerBuilder("redis:7.2-alpine")
        .WithPortBinding(6379, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Ready to accept connections"))
        .Build();

    public string ConnectionString => $"{Container.Hostname}:{Container.GetMappedPublicPort(6379)}";

    public Task InitializeAsync() => Container.StartAsync();

    public Task DisposeAsync() => Container.DisposeAsync().AsTask();
}

public class HealthTests(RedisFixture redis) : IClassFixture<RedisFixture>
{
    [Fact]
    public async Task Ready_follows_Redis_and_live_stays_200()
    {
        await using var app = await StartAsync(redis.ConnectionString);
        (await app.WaitForReadyAsync(HttpStatusCode.OK)).ShouldBe(HttpStatusCode.OK);

        await redis.Container.PauseAsync();
        try
        {
            (await app.WaitForReadyAsync(HttpStatusCode.ServiceUnavailable)).ShouldBe(HttpStatusCode.ServiceUnavailable);
            (await app.LiveAsync()).ShouldBe(HttpStatusCode.OK);
        }
        finally
        {
            await redis.Container.UnpauseAsync();
        }

        (await app.WaitForReadyAsync(HttpStatusCode.OK)).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Ready_is_503_when_Redis_refuses_connections()
    {
        await using var app = await StartAsync("127.0.0.1:1");

        (await app.ReadyAsync()).ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await app.LiveAsync()).ShouldBe(HttpStatusCode.OK);
    }

    private static Task<HealthTestApp> StartAsync(string connectionString) =>
        HealthTestApp.StartAsync(services => services
            .AddStackExchangeRedisCache(options => options.Configuration = connectionString)
            .AddBasketHealthChecks());
}

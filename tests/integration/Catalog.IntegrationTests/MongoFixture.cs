using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace Catalog.IntegrationTests;

/// <summary>One MongoDB container for the test class.</summary>
public sealed class MongoFixture : IAsyncLifetime
{
    public IContainer Container { get; } = new ContainerBuilder("mongo:7.0")
        .WithPortBinding(27017, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Waiting for connections"))
        .Build();

    public string ConnectionString => $"mongodb://{Container.Hostname}:{Container.GetMappedPublicPort(27017)}";

    public Task InitializeAsync() => Container.StartAsync();

    public Task DisposeAsync() => Container.DisposeAsync().AsTask();
}

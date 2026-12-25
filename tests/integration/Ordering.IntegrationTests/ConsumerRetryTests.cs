using EventBus.Messages.Common;
using MassTransit;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using Ordering.API.Extensions;
using Ordering.Application.Extensions;
using Ordering.Core.Entities;
using Ordering.Core.Repositories;

namespace Ordering.IntegrationTests;

/// <summary>
/// Retry policy of the consumers, with the endpoint configuration of Program.cs, the in-memory
/// transport and no database.
/// </summary>
public class ConsumerRetryTests : IAsyncLifetime
{
    // An invalid message that is retried needs about a minute to reach the error queue.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);

    private readonly IOrderRepository _orders = Substitute.For<IOrderRepository>();
    private readonly TaskCompletionSource<string> _errorQueue = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<Order> _saved = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private ServiceProvider _provider = null!;
    private ITestHarness _harness = null!;
    private int _attempts;

    public async Task InitializeAsync()
    {
        // The consumer makes this call once for each attempt.
        _orders.ExistsByCorrelationIdAsync(Arg.Any<string>()).Returns(_ =>
        {
            Interlocked.Increment(ref _attempts);
            return false;
        });
        _orders.AddAsync(Arg.Any<Order>()).Returns(call =>
        {
            _saved.TrySetResult(call.Arg<Order>());
            return call.Arg<Order>();
        });

        _provider = new ServiceCollection()
            .AddLogging()
            .AddApplicationServices()
            .AddScoped(_ => _orders)
            .AddScoped(_ => Substitute.For<IActivityRepository>())
            .AddMassTransitTestHarness(x =>
            {
                x.AddOrderingConsumers();
                x.UsingInMemory((ctx, cfg) =>
                {
                    cfg.ConfigureOrderingEndpoints(ctx);
                    cfg.ReceiveEndpoint($"{EventBusConstant.BasketCheckoutQueue}_error", endpoint =>
                    {
                        endpoint.ConfigureConsumeTopology = false;
                        endpoint.Handler<BasketCheckoutEvent>(context =>
                        {
                            _errorQueue.TrySetResult(context.Message.CorrelationId);
                            return Task.CompletedTask;
                        });
                    });
                });
            })
            .BuildServiceProvider();
        _harness = _provider.GetRequiredService<ITestHarness>();
        await _harness.Start();
    }

    public async Task DisposeAsync() => await _provider.DisposeAsync();

    [Fact]
    public async Task Invalid_message_goes_to_the_error_queue_after_one_attempt()
    {
        var checkout = NewCheckout(email: "");

        await SendAsync(checkout);

        (await _errorQueue.Task.WaitAsync(Timeout)).ShouldBe(checkout.CorrelationId);
        _attempts.ShouldBe(1);
        _saved.Task.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task Transient_failure_is_retried()
    {
        _orders.ExistsByCorrelationIdAsync(Arg.Any<string>()).Returns(_ =>
            Interlocked.Increment(ref _attempts) == 1 ? throw new TimeoutException("database is not available") : false);
        var checkout = NewCheckout(email: "a@example.com");

        await SendAsync(checkout);

        (await _saved.Task.WaitAsync(Timeout)).CorrelationId.ShouldBe(checkout.CorrelationId);
        _attempts.ShouldBe(2);
        _errorQueue.Task.IsCompleted.ShouldBeFalse();
    }

    private async Task SendAsync(BasketCheckoutEvent checkout)
    {
        var endpoint = await _harness.Bus.GetSendEndpoint(new Uri($"queue:{EventBusConstant.BasketCheckoutQueue}"));
        await endpoint.Send(checkout);
    }

    private static BasketCheckoutEvent NewCheckout(string email) => new()
    {
        UserName = "alice", TotalPrice = 10, FirstName = "Alice", LastName = "Smith", EmailAddress = email
    };
}

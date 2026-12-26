using System.Threading.RateLimiting;
using Basket.Application.Pricing;
using Common.Api;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Basket.API.Extensions;

/// <summary>Bound from the <c>CheckoutLimit</c> configuration section. Each customer has their own count.</summary>
public class CheckoutLimitOptions
{
    public const string SectionName = "CheckoutLimit";

    /// <summary>
    /// Checkouts that are allowed without a pause. More than one, because a customer confirms again
    /// at once after a price changed.
    /// </summary>
    public int Burst { get; set; } = 3;

    /// <summary>After the burst, one more checkout is allowed each time this many seconds have passed.</summary>
    public double SecondsPerCheckout { get; set; } = 3;
}

/// <summary>
/// Limits the checkouts of each customer, v1 and v2 together. The key is the checked "sub" of the
/// token, never a header. Each pod counts alone.
/// </summary>
public static class CheckoutLimit
{
    public const string Policy = "checkout";

    public static IServiceCollection AddCheckoutLimit(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<CheckoutLimitOptions>().Bind(configuration.GetSection(CheckoutLimitOptions.SectionName))
            .Validate(options => options.Burst is >= 1 and <= 100, "CheckoutLimit:Burst must be from 1 to 100.")
            .Validate(options => options.SecondsPerCheckout is >= 0.1 and <= 3600,
                "CheckoutLimit:SecondsPerCheckout must be from 0.1 to 3600.")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.AddRateLimiter(limiter =>
        {
            limiter.AddPolicy(Policy, context =>
            {
                // Authorization ran before, so there is a user. A token without "sub" gets 403 later.
                var customer = context.User.OwnerId() ?? "";
                var provider = context.RequestServices;
                return RateLimitPartition.Get(customer, _ => new CheckoutBucket(
                    provider.GetRequiredService<IOptions<CheckoutLimitOptions>>().Value,
                    provider.GetRequiredService<TimeProvider>()));
            });
            // The exception handler writes the answer, so it has the form of the other errors.
            limiter.OnRejected = (context, _) => throw BasketErrors.TooManyRequests(
                context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait) ? wait : TimeSpan.Zero);
        });
        return services;
    }
}

/// <summary>
/// A token bucket for one customer. The limiter of .NET has no setting for the clock, so a test
/// could not check when the next checkout is allowed.
/// </summary>
public sealed class CheckoutBucket(CheckoutLimitOptions options, TimeProvider clock) : RateLimiter
{
    private readonly Lock _lock = new();
    private readonly TimeSpan _perCheckout = TimeSpan.FromSeconds(options.SecondsPerCheckout);
    private readonly long _start = clock.GetTimestamp();

    // The time, counted from _start, when the bucket is full again.
    private TimeSpan _full = TimeSpan.Zero;
    private long _allowed;
    private long _refused;

    private TimeSpan Now => clock.GetElapsedTime(_start);

    /// <summary>
    /// .NET removes a limiter that is idle for some time. A bucket that is not full must stay,
    /// because a new bucket would be full.
    /// </summary>
    public override TimeSpan? IdleDuration
    {
        get
        {
            lock (_lock)
            {
                var idle = Now - _full;
                return idle >= TimeSpan.Zero ? idle : null;
            }
        }
    }

    public override RateLimiterStatistics GetStatistics()
    {
        lock (_lock)
        {
            return new RateLimiterStatistics
            {
                CurrentAvailablePermits = options.Burst - (int)Math.Ceiling(Missing() / _perCheckout),
                TotalSuccessfulLeases = _allowed,
                TotalFailedLeases = _refused
            };
        }
    }

    protected override RateLimitLease AttemptAcquireCore(int permitCount)
    {
        lock (_lock)
        {
            // The time that the bucket needs to fill up, with this request.
            var missing = Missing() + permitCount * _perCheckout;
            var wait = missing - options.Burst * _perCheckout;
            if (wait > TimeSpan.Zero)
            {
                _refused++;
                return new Lease(wait);
            }

            if (permitCount > 0)
            {
                _full = Now + missing;
                _allowed++;
            }

            return new Lease(null);
        }
    }

    // No queue: a request over the limit gets its answer at once.
    protected override ValueTask<RateLimitLease> AcquireAsyncCore(int permitCount, CancellationToken cancellationToken) =>
        ValueTask.FromResult(AttemptAcquireCore(permitCount));

    private TimeSpan Missing()
    {
        var missing = _full - Now;
        return missing > TimeSpan.Zero ? missing : TimeSpan.Zero;
    }

    private sealed class Lease(TimeSpan? wait) : RateLimitLease
    {
        public override bool IsAcquired => wait is null;

        public override IEnumerable<string> MetadataNames => wait is null ? [] : [MetadataName.RetryAfter.Name];

        public override bool TryGetMetadata(string metadataName, out object? metadata)
        {
            metadata = metadataName == MetadataName.RetryAfter.Name ? wait : null;
            return metadata is not null;
        }
    }
}

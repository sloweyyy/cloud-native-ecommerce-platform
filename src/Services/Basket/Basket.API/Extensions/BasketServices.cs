using Basket.Application.GrpcService;
using Basket.Application.Pricing;
using Basket.Core.Repositories;
using Basket.Infrastructure.Repositories;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Basket.API.Extensions;

public static class BasketServices
{
    public static IServiceCollection AddBasketStorage(this IServiceCollection services, string? connectionString)
    {
        services.AddStackExchangeRedisCache(options => options.Configuration = connectionString);
        // Opened with the first request. If Redis is down then, the connection comes back by itself.
        services.AddSingleton<IConnectionMultiplexer>(_ =>
        {
            var options = ConfigurationOptions.Parse(connectionString ?? "");
            options.AbortOnConnectFail = false;
            return ConnectionMultiplexer.Connect(options);
        });
        services.AddScoped<IBasketRepository, BasketRepository>();
        return services;
    }

    /// <summary>Prices come from Catalog, discounts from Discount. The service does not start without CatalogUrl.</summary>
    public static IServiceCollection AddBasketPricing(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<CatalogOptions>().Bind(configuration.GetSection(CatalogOptions.SectionName))
            .Validate(options => options.HasUsableUrl, "CatalogSettings:CatalogUrl must be an http or https address.")
            .Validate(options => options.TimeoutSeconds is > 0 and <= 30,
                "CatalogSettings:TimeoutSeconds must be more than 0 and not more than 30.")
            .ValidateOnStart();
        services.AddHttpClient<IProductCatalog, CatalogClient>((provider, client) =>
            {
                var url = provider.GetRequiredService<IOptions<CatalogOptions>>().Value.CatalogUrl!;
                client.BaseAddress = new Uri(url.TrimEnd('/') + "/");
                client.MaxResponseContentBufferSize = CatalogClient.MaxAnswerBytes;
            })
            // A redirect could lead to another host.
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers();

        services.Configure<DiscountGrpcOptions>(configuration.GetSection(DiscountGrpcOptions.SectionName));
        services.AddScoped<IDiscountService, DiscountGrpcService>();
        services.AddScoped<BasketPricing>();
        return services;
    }
}

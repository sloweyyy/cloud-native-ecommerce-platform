using System.Text.Json;
using Basket.Core.Entities;
using Basket.Core.Repositories;
using Microsoft.Extensions.Caching.Distributed;
using StackExchange.Redis;

namespace Basket.Infrastructure.Repositories;

public class BasketRepository : IBasketRepository
{
    // Newtonsoft's default was case-insensitive matching; System.Text.Json is
    // case-sensitive by default. Match the old behaviour so existing cached
    // baskets continue to deserialize.
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    // The cache stores a value as a Redis hash, and the text is in its field "data". Redis runs a
    // script as one step, so no other request can come between the comparison and the change.
    // ARGV[1]: the expected checkout id. ARGV[2]: the new basket, or empty to delete it.
    private const string ChangeIfSame = """
        local data = redis.call('HGET', KEYS[1], 'data')
        if not data then return 0 end
        local id = cjson.decode(data)['CheckoutId'] or '00000000-0000-0000-0000-000000000000'
        if id ~= ARGV[1] then return 0 end
        if ARGV[2] == '' then redis.call('DEL', KEYS[1]) else redis.call('HSET', KEYS[1], 'data', ARGV[2]) end
        return 1
        """;

    private readonly IDistributedCache _redisCache;
    private readonly IConnectionMultiplexer _redis;

    public BasketRepository(IDistributedCache redisCache, IConnectionMultiplexer redis)
    {
        _redisCache = redisCache;
        _redis = redis;
    }

    public async Task<ShoppingCart?> GetBasket(string userName)
    {
        var basket = await _redisCache.GetStringAsync(userName);
        if (string.IsNullOrEmpty(basket)) return null;
        return JsonSerializer.Deserialize<ShoppingCart>(basket, JsonOptions);
    }

    public async Task<ShoppingCart> UpdateBasket(ShoppingCart shoppingCart)
    {
        shoppingCart.CheckoutId = Guid.NewGuid();
        await _redisCache.SetStringAsync(shoppingCart.UserName, JsonSerializer.Serialize(shoppingCart));
        return shoppingCart;
    }

    public Task<bool> ReplaceBasket(ShoppingCart shoppingCart, Guid expectedCheckoutId) =>
        ChangeAsync(shoppingCart.UserName, expectedCheckoutId, JsonSerializer.Serialize(shoppingCart));

    public async Task DeleteBasket(string userName)
    {
        await _redisCache.RemoveAsync(userName);
    }

    public Task<bool> DeleteBasket(string userName, Guid expectedCheckoutId) =>
        ChangeAsync(userName, expectedCheckoutId, "");

    private async Task<bool> ChangeAsync(string userName, Guid expectedCheckoutId, string basket) =>
        (bool)await _redis.GetDatabase()
            .ScriptEvaluateAsync(ChangeIfSame, [userName], [expectedCheckoutId.ToString(), basket]);
}

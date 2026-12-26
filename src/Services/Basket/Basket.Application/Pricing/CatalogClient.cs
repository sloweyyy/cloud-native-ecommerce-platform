using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Basket.Application.Pricing;

/// <summary>
/// Reads products from Catalog over HTTP. The address comes only from the configuration. There is
/// no retry and no old price: an answer that is late, too large or not complete is an error.
/// </summary>
public class CatalogClient(HttpClient http, IOptions<CatalogOptions> options, ILogger<CatalogClient> logger)
    : IProductCatalog
{
    /// <summary>A larger answer is an error.</summary>
    public const int MaxAnswerBytes = 256 * 1024;

    public async Task<IReadOnlyDictionary<string, CatalogProduct?>> GetProducts(IReadOnlyCollection<string> ids,
        CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.TimeoutSeconds));
        try
        {
            var products = await Task.WhenAll(ids.Select(async id => (id, product: await GetProduct(id, timeout.Token))));
            return products.ToDictionary(entry => entry.id, entry => entry.product);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested &&
                                   ex is HttpRequestException or JsonException or IOException or OperationCanceledException)
        {
            logger.LogWarning("Catalog gave no usable answer for {Count} products: {Error}", ids.Count, ex.Message);
            throw BasketErrors.PricesDoNotAnswer();
        }
    }

    private async Task<CatalogProduct?> GetProduct(string id, CancellationToken cancellationToken)
    {
        // BasketPricing lets only ids of 24 hex digits through. The escaping is a second guard.
        using var response = await http.GetAsync($"api/v1/Catalog/GetProductById/{Uri.EscapeDataString(id)}",
            cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var product = JsonSerializer.Deserialize<Answer>(body, JsonSerializerOptions.Web);
        if (product?.Price is not { } price || string.IsNullOrEmpty(product.Name) ||
            !string.Equals(product.Id, id, StringComparison.OrdinalIgnoreCase))
            throw new JsonException("The answer is not the product that was asked for.");
        return new CatalogProduct(id, product.Name, product.ImageFile, price);
    }

    private sealed record Answer(string? Id, string? Name, string? ImageFile, decimal? Price);
}

using System.Text.RegularExpressions;
using Basket.Application.GrpcService;
using Basket.Core.Entities;
using Common.Exceptions;
using Microsoft.Extensions.Configuration;

namespace Basket.Application.Pricing;

/// <summary>What a customer can choose. Everything else comes from Catalog and Discount.</summary>
public record BasketLine(string? ProductId, int Quantity);

/// <summary>The items with current prices, and the products that nobody can buy.</summary>
public record PricedBasket(List<ShoppingCartItem> Items, IReadOnlyList<string> Unavailable);

/// <summary>Sets name, image, price and discount of basket items.</summary>
public partial class BasketPricing(IProductCatalog catalog, IDiscountService discounts, IConfiguration configuration)
{
    public const int MaxQuantity = 100;
    public const int MaxProducts = 50;

    /// <param name="discountRequired">
    /// False: without an answer from Discount, the items have no discount. True: it is an error.
    /// </param>
    public async Task<PricedBasket> Price(IEnumerable<BasketLine> lines, bool discountRequired,
        CancellationToken cancellationToken)
    {
        var quantities = Merge(lines);
        var usable = quantities.Keys.Where(id => ProductId().IsMatch(id)).ToList();
        var products = usable.Count == 0
            ? new Dictionary<string, CatalogProduct?>()
            : await catalog.GetProducts(usable, cancellationToken);

        // A price of zero is a mistake in Catalog. It must not become a free order.
        var unavailable = quantities.Keys
            .Where(id => products.GetValueOrDefault(id) is not { Price: > 0 }).ToList();
        if (unavailable.Count > 0) return new PricedBasket([], unavailable);

        var items = await Task.WhenAll(quantities.Select(async line =>
        {
            var product = products[line.Key]!;
            var discount = await Discount(product, discountRequired, cancellationToken);
            return new ShoppingCartItem
            {
                ProductId = product.Id,
                ProductName = product.Name,
                ImageFile = product.ImageFile ?? "",
                Quantity = line.Value,
                OriginalPrice = product.Price,
                DiscountAmount = discount,
                Price = product.Price - discount
            };
        }));
        return new PricedBasket([.. items], []);
    }

    private async Task<decimal> Discount(CatalogProduct product, bool required, CancellationToken cancellationToken)
    {
        if (configuration.GetValue<bool>("BypassDiscount:Enabled")) return 0;
        var coupon = required
            ? await discounts.FindDiscount(product.Name, cancellationToken) ?? throw BasketErrors.PricesDoNotAnswer()
            : await discounts.GetDiscount(product.Name, cancellationToken);
        // A coupon larger than the price must not produce a negative price.
        return Math.Clamp(coupon.Amount, 0, product.Price);
    }

    /// <summary>One line for each product, in the order of the request. The limits count after the merge.</summary>
    private static Dictionary<string, int> Merge(IEnumerable<BasketLine> lines)
    {
        var sums = new Dictionary<string, long>();
        foreach (var line in lines)
        {
            var id = line.ProductId?.ToLowerInvariant() ?? "";
            // long: the sum of many large quantities must not become a small number.
            var sum = sums.GetValueOrDefault(id) + line.Quantity;
            if (line.Quantity < 1 || sum > MaxQuantity)
                throw new ProblemException(400, BasketErrors.QuantityNotAllowed,
                    $"The quantity of a product must be from 1 to {MaxQuantity}.", [id]);
            sums[id] = sum;
        }

        if (sums.Count > MaxProducts)
            throw new ProblemException(400, BasketErrors.TooManyProducts,
                $"A basket can have {MaxProducts} different products.");
        return sums.ToDictionary(entry => entry.Key, entry => (int)entry.Value);
    }

    // \z and not $: $ also accepts a line break at the end.
    [GeneratedRegex(@"\A[0-9a-f]{24}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ProductId();
}

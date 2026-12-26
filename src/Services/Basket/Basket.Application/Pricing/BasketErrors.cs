using Common.Exceptions;

namespace Basket.Application.Pricing;

/// <summary>The errors of baskets and checkout. The web app reads the codes.</summary>
public static class BasketErrors
{
    public const string PriceChanged = "basket-price-changed";
    public const string ProductUnavailable = "product-unavailable";
    public const string PricesNotAvailable = "prices-not-available";
    public const string QuantityNotAllowed = "quantity-not-allowed";
    public const string TooManyProducts = "too-many-products";
    public const string TooManyCheckouts = "too-many-requests";

    public static ProblemException PricesDoNotAnswer() => new(503, PricesNotAvailable,
        "The current prices are not available. Please try again later.");

    public static ProblemException PricesHaveChanged(IReadOnlyList<string> productIds) => new(409, PriceChanged,
        "Prices in the basket have changed. Check the new prices and confirm again.", productIds);

    public static ProblemException TooManyRequests(TimeSpan wait) => new(429, TooManyCheckouts,
        "Too many checkouts in a short time. Please wait a few seconds.", retryAfter: wait);

    public static ProblemException UnknownProduct(IReadOnlyList<string> productIds) => new(400, ProductUnavailable,
        "A product does not exist or is not for sale.", productIds);

    public static ProblemException ProductIsGone(IReadOnlyList<string> productIds, IEnumerable<string?> names) => new(409,
        ProductUnavailable, $"Not for sale any more: {string.Join(", ", names)}. Remove it from the basket.", productIds);
}

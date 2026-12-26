namespace Basket.Application.Pricing;

/// <summary>The data of a product that Basket needs. It comes only from Catalog.</summary>
public record CatalogProduct(string Id, string Name, string? ImageFile, decimal Price);

public interface IProductCatalog
{
    /// <summary>
    /// Reads the products. The value is null for a product that does not exist. Throws
    /// <c>prices-not-available</c> when Catalog does not give a usable answer for all of them.
    /// </summary>
    Task<IReadOnlyDictionary<string, CatalogProduct?>> GetProducts(IReadOnlyCollection<string> ids,
        CancellationToken cancellationToken = default);
}

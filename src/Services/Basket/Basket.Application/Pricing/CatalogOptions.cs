namespace Basket.Application.Pricing;

/// <summary>Bound from the <c>CatalogSettings</c> configuration section.</summary>
public class CatalogOptions
{
    public const string SectionName = "CatalogSettings";

    /// <summary>The address of Catalog inside the network, for example http://catalog.api:80.</summary>
    public string? CatalogUrl { get; set; }

    /// <summary>The time for all product calls of one request together, in seconds.</summary>
    public double TimeoutSeconds { get; set; } = 3;

    public bool HasUsableUrl =>
        Uri.TryCreate(CatalogUrl, UriKind.Absolute, out var url) && (url.Scheme == "http" || url.Scheme == "https");
}

namespace Catalog.Core.Services;

/// <summary>
/// Turns the stored image of a product into the address for the browser, and back. The database
/// holds only the key, for example "products/laptop.png". The host always comes from the settings.
/// </summary>
public interface IImageAddresses
{
    /// <summary>The address for the browser. Empty when the stored value has no usable key.</summary>
    string PublicUrl(string? storedImage);

    /// <summary>
    /// The key of a stored image. Older databases hold a full address, with the host of that time.
    /// Null when there is no usable key.
    /// </summary>
    string? KeyOf(string? storedImage);

    /// <summary>
    /// The key to store for an image that a client sends. Accepts a key or a public address of
    /// this service. Anything else is a bad request.
    /// </summary>
    string? KeyFromRequest(string? image);
}

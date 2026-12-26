using Catalog.Core.Services;
using Common.Exceptions;
using Microsoft.Extensions.Options;

namespace Catalog.Infrastructure.Services;

public class ImageAddresses(IOptions<AwsS3Settings> options) : IImageAddresses
{
    private readonly AwsS3Settings _settings = options.Value;

    // Ends with a slash, so a longer host name cannot match it.
    private readonly string _publicBase = (string.IsNullOrEmpty(options.Value.PublicBaseUrl)
        ? $"https://{options.Value.BucketName}.s3.{options.Value.Region}.amazonaws.com"
        : options.Value.PublicBaseUrl.TrimEnd('/')) + "/";

    public string PublicUrl(string? storedImage) => KeyOf(storedImage) is { } key
        ? _publicBase + string.Join('/', key.Split('/').Select(Uri.EscapeDataString))
        : string.Empty;

    public string? KeyOf(string? storedImage)
    {
        if (string.IsNullOrWhiteSpace(storedImage)) return null;
        if (!Uri.TryCreate(storedImage, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return IsKey(storedImage) ? storedImage : null;

        // http://host/bucket/key or https://bucket.host/key. The host is not used.
        var path = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
        if (path.StartsWith(_settings.BucketName + "/", StringComparison.Ordinal))
            path = path[(_settings.BucketName.Length + 1)..];
        if (IsKey(path)) return path;

        // The bucket had another name.
        path = path[(path.IndexOf('/') + 1)..];
        return IsKey(path) ? path : null;
    }

    public string? KeyFromRequest(string? image)
    {
        if (string.IsNullOrWhiteSpace(image)) return image;

        var key = image.StartsWith(_publicBase, StringComparison.Ordinal)
            ? Uri.UnescapeDataString(image[_publicBase.Length..])
            : image;
        return IsKey(key)
            ? key
            : throw new BadRequestException("ImageFile must be the address of an uploaded image.");
    }

    private bool IsKey(string value) =>
        value.StartsWith(_settings.ImagePrefix, StringComparison.Ordinal) &&
        !value.Any(c => c is '\\' or '?' or '#' || char.IsControl(c)) &&
        value.Split('/').All(part => part is not ("" or "." or ".."));
}

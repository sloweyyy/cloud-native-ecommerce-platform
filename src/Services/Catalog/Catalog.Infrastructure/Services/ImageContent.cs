namespace Catalog.Infrastructure.Services;

/// <summary>
/// Finds the image type from the first bytes of a file. The file name and the content type of the
/// client are not proof. SVG is not in the list: it can contain scripts.
/// </summary>
public static class ImageContent
{
    private const int HeaderLength = 16;

    public static async Task<(string Extension, string ContentType)?> DetectAsync(Stream image)
    {
        var header = new byte[HeaderLength];
        var length = await image.ReadAtLeastAsync(header, HeaderLength, throwOnEndOfStream: false);
        image.Position = 0;
        return length == HeaderLength ? Detect(header) : null;
    }

    private static (string, string)? Detect(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) &&
            header[12..].StartsWith("IHDR"u8)) return (".png", "image/png");
        if (header.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return (".jpg", "image/jpeg");
        if (header.StartsWith("RIFF"u8) && header[8..].StartsWith("WEBPVP8"u8)) return (".webp", "image/webp");
        return null;
    }
}

namespace Catalog.Core.Services;

/// <summary>
/// Stores the product images in S3
/// </summary>
public interface IImageStorageService
{
    /// <summary>
    /// Checks and uploads an image
    /// </summary>
    /// <param name="imageStream">The image. It must be seekable.</param>
    /// <param name="fileName">The original file name</param>
    /// <returns>The key of the new image</returns>
    /// <exception cref="ArgumentException">The file is too large or is not an allowed image.</exception>
    Task<string> UploadImageAsync(Stream imageStream, string fileName);

    /// <summary>
    /// Deletes an image
    /// </summary>
    /// <param name="storedImage">The image as it is stored in the product</param>
    /// <returns>True if deletion was successful, false otherwise</returns>
    Task<bool> DeleteImageAsync(string storedImage);

    /// <summary>
    /// True when the bucket has an image with this key
    /// </summary>
    Task<bool> ImageExistsAsync(string key);
}

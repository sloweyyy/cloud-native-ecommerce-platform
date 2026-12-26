using Catalog.Application.Commands;
using Catalog.Core.Entities;
using Catalog.Core.Repositories;
using Catalog.Core.Services;
using Common.Mediator;
using Microsoft.Extensions.Logging;

namespace Catalog.Application.Handlers;

public class UpdateProductCommandHandler : IRequestHandler<UpdateProductCommand, bool>
{
    private readonly IProductRepository _productRepository;
    private readonly IImageStorageService _imageStorageService;
    private readonly IImageAddresses _images;
    private readonly ILogger<UpdateProductCommandHandler> _logger;

    public UpdateProductCommandHandler(
        IProductRepository productRepository,
        IImageStorageService imageStorageService,
        IImageAddresses images,
        ILogger<UpdateProductCommandHandler> logger)
    {
        _productRepository = productRepository;
        _imageStorageService = imageStorageService;
        _images = images;
        _logger = logger;
    }

    public async Task<bool> Handle(UpdateProductCommand request, CancellationToken cancellationToken)
    {
        // Get the existing product to check if image URL has changed
        var existingProduct = await _productRepository.GetProduct(request.Id);

        if (existingProduct == null)
        {
            _logger.LogWarning("Product not found for update: Id={ProductId}", request.Id);
            return false;
        }

        var newImage = _images.KeyFromRequest(request.ImageFile);

        // Update the product first; the old image must survive if the DB write fails.
        var updated = await _productRepository.UpdateProduct(new Product
        {
            Id = request.Id,
            Description = request.Description,
            ImageFile = newImage,
            Name = request.Name,
            Price = request.Price,
            Summary = request.Summary,
            Brands = request.Brands,
            Types = request.Types
        });

        if (!updated)
        {
            _logger.LogWarning("Product update was not applied: Id={ProductId}", request.Id);
            return false;
        }

        _logger.LogInformation("Successfully updated product: Id={ProductId}", request.Id);

        // The image changed and the product no longer references the old one: clean it up. Compare
        // the keys: an older product holds a full address of the same image.
        if (_images.KeyOf(existingProduct.ImageFile) is { } oldImage &&
            !string.IsNullOrWhiteSpace(newImage) &&
            oldImage != newImage)
        {
            await DeleteOldImageAsync(request.Id, oldImage);
        }

        return true;
    }

    private async Task DeleteOldImageAsync(string productId, string oldImageUrl)
    {
        try
        {
            var deleted = await _imageStorageService.DeleteImageAsync(oldImageUrl);
            if (deleted)
            {
                _logger.LogInformation("Successfully deleted old product image from S3: ProductId={ProductId}, OldImageUrl={OldImageUrl}",
                    productId, oldImageUrl);
            }
            else
            {
                _logger.LogWarning("Failed to delete old product image from S3 (may not be an S3 URL): ProductId={ProductId}, OldImageUrl={OldImageUrl}",
                    productId, oldImageUrl);
            }
        }
        catch (Exception ex)
        {
            // The product is already updated; an orphaned image is preferable to failing the request.
            _logger.LogError(ex, "Error deleting old product image from S3: ProductId={ProductId}, OldImageUrl={OldImageUrl}",
                productId, oldImageUrl);
        }
    }
}
using Catalog.Infrastructure.Services;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace Catalog.API.Filters;

/// <summary>
/// Refuses a too large upload before the body is read. It runs after the sign-in check and before
/// the form is read.
/// </summary>
public sealed class ImageSizeLimitFilter(IOptions<ImageSettings> settings) : IResourceFilter
{
    // The form around the file: boundaries and headers.
    private const int FormOverhead = 64 * 1024;

    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var limit = settings.Value.MaxFileSizeInMB * 1024L * 1024L + FormOverhead;

        if (context.HttpContext.Request.ContentLength > limit)
        {
            context.Result = new ObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status413PayloadTooLarge,
                Title = "Payload too large",
                Detail = $"An image can have at most {settings.Value.MaxFileSizeInMB} MB."
            }) { StatusCode = StatusCodes.Status413PayloadTooLarge };
            return;
        }

        // A request without Content-Length: the server stops reading at the limit.
        if (context.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } feature)
            feature.MaxRequestBodySize = limit;
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}

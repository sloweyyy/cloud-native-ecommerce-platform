using Common.Logging;
using Common.Mediator;
using Microsoft.Extensions.Logging;
using Ordering.Application.Commands;

namespace Ordering.Application.Behaviour;

public class UnhandledExceptionBehaviour<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    private readonly ILogger<TRequest> _logger;

    public UnhandledExceptionBehaviour(ILogger<TRequest> logger)
    {
        _logger = logger;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        try
        {
            return await next();
        }
        catch (Exception ex)
        {
            // Do not log the request: it holds names, email addresses and postal addresses.
            var identifier = LogSanitizer.Sanitize((request as ILogIdentifier)?.LogIdentifier ?? "a request without an identifier");
            _logger.LogError(ex, "{RequestName} failed for {RequestIdentifier}", typeof(TRequest).Name, identifier);
            throw;
        }
    }
}
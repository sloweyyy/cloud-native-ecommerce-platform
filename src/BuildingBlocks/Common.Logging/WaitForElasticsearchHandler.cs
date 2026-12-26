using System.Net;

namespace Common.Logging;

/// <summary>
/// Sends a batch of log lines again while Elasticsearch is not reachable or too busy. The sink
/// drops the whole batch after one failed request, whatever its own retry options say.
/// The timeout of the request ends the attempts.
/// </summary>
internal sealed class WaitForElasticsearchHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    private static readonly TimeSpan LongestDelay = TimeSpan.FromSeconds(10);

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // Keep the bytes, so that each attempt sends the same lines.
        if (request.Content is not null) await request.Content.LoadIntoBufferAsync(cancellationToken);

        for (var delay = TimeSpan.FromSeconds(1); ; delay = Min(delay * 2, LongestDelay))
        {
            try
            {
                var response = await base.SendAsync(request, cancellationToken);
                if (!IsTemporary(response.StatusCode)) return response;
                response.Dispose();
            }
            catch (HttpRequestException)
            {
                // No connection. Try again.
            }

            await Task.Delay(delay, cancellationToken);
        }
    }

    private static bool IsTemporary(HttpStatusCode status) => status is HttpStatusCode.TooManyRequests
        or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
}

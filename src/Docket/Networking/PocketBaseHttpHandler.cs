using System.Net;
using Microsoft.Extensions.Logging;

namespace Docket.Networking;

public sealed class PocketBaseHttpHandler : DelegatingHandler
{
    private readonly ILogger<PocketBaseHttpHandler> _logger;

    public PocketBaseHttpHandler(ILogger<PocketBaseHttpHandler> logger)
    {
        _logger = logger;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException exception) when (exception.StatusCode is null)
        {
            _logger.LogWarning(
                exception,
                "Network request {Method} {RequestUri} failed before receiving a response",
                request.Method,
                request.RequestUri
            );

            // PocketBaseSharp 1.1.0 reads HttpRequestException.StatusCode.Value in its
            // catch block. Supply a status code so it returns a failed Result instead
            // of throwing InvalidOperationException for connection failures.
            throw new HttpRequestException(
                "Unable to reach the server.",
                exception,
                HttpStatusCode.ServiceUnavailable
            );
        }
    }
}

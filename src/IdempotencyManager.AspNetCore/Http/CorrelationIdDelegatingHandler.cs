using IdempotencyManager.Correlation;
using Microsoft.Extensions.Options;

namespace IdempotencyManager.AspNetCore.Http;

/// <summary>Propaga el CorrelationId actual a las llamadas salientes de un <see cref="HttpClient"/>.</summary>
public sealed class CorrelationIdDelegatingHandler(ICorrelationIdAccessor accessor, IOptions<CorrelationIdOptions> options)
    : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var header = options.Value.HeaderName;
        if (accessor.CorrelationId is { Length: > 0 } id && !request.Headers.Contains(header))
        {
            request.Headers.TryAddWithoutValidation(header, id);
        }

        return base.SendAsync(request, cancellationToken);
    }
}

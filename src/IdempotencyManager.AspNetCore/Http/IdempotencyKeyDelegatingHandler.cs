using IdempotencyManager.Options;
using Microsoft.Extensions.Options;

namespace IdempotencyManager.AspNetCore.Http;

/// <summary>
/// Agrega una Idempotency-Key a las llamadas salientes con métodos protegidos (POST y PATCH por defecto) que no la traigan.
/// La key se genera una sola vez por <see cref="HttpRequestMessage"/>, así que los reintentos de Polly o de
/// Microsoft.Extensions.Http.Resilience reenvían la misma key.
/// </summary>
public sealed class IdempotencyKeyDelegatingHandler(IOptions<IdempotencyOptions> options) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var o = options.Value;
        if (o.Methods.Contains(request.Method.Method) && !request.Headers.Contains(o.IdempotencyKeyHeader))
        {
            request.Headers.TryAddWithoutValidation(o.IdempotencyKeyHeader, Guid.NewGuid().ToString());
        }

        return base.SendAsync(request, cancellationToken);
    }
}

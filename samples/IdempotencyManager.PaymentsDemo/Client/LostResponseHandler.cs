namespace IdempotencyManager.PaymentsDemo.Client;

/// <summary>
/// Simula el peor fallo de red: el servidor procesa la petición, pero la respuesta nunca llega al cliente.
/// Solo descarta la primera respuesta de las peticiones marcadas con <see cref="LoseFirstResponse"/>.
/// </summary>
public sealed class LostResponseHandler : DelegatingHandler
{
    public static readonly HttpRequestOptionsKey<bool> LoseFirstResponse = new("demo.lose-first-response");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);
        if (request.Options.TryGetValue(LoseFirstResponse, out var lose) && lose)
        {
            request.Options.Set(LoseFirstResponse, false);
            response.Dispose();
            throw new HttpRequestException("Conexión perdida antes de recibir la respuesta (simulado).");
        }

        return response;
    }
}

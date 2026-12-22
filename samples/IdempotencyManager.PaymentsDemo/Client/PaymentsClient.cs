using System.Net;
using System.Net.Http.Json;
using IdempotencyManager.PaymentsDemo.Api;

namespace IdempotencyManager.PaymentsDemo.Client;

public sealed record PaymentResult(HttpStatusCode Status, bool Replayed, Payment? Payment);

/// <summary>Cliente tipado de la API de pagos.</summary>
public sealed class PaymentsClient(HttpClient http)
{
    /// <param name="request">Pago a realizar.</param>
    /// <param name="idempotencyKey">
    /// Key de negocio. Si es <c>null</c>, <c>AddIdempotencyKey()</c> genera una que se conserva entre reintentos.
    /// </param>
    /// <param name="merchant">Comercio que cobra.</param>
    /// <param name="loseFirstResponse">Simula que la primera respuesta se pierde en la red.</param>
    /// <param name="ct">Token de cancelación.</param>
    public async Task<PaymentResult> PayAsync(
        PaymentRequest request,
        string? idempotencyKey = null,
        string merchant = "tienda-a",
        bool loseFirstResponse = false,
        CancellationToken ct = default)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, "/payments") { Content = JsonContent.Create(request) };
        message.Headers.Add(PaymentsApi.ClientIdHeader, merchant);
        message.Options.Set(LostResponseHandler.LoseFirstResponse, loseFirstResponse);
        if (idempotencyKey is not null)
        {
            message.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        using var response = await http.SendAsync(message, ct);
        var payment = response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<Payment>(ct) : null;
        return new PaymentResult(response.StatusCode, response.Headers.Contains("Idempotent-Replayed"), payment);
    }
}

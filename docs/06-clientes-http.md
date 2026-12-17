# Clientes HTTP (llamadas salientes)

Cuando tu API llama a otros servicios, la librería ofrece dos handlers para `HttpClient`.

```csharp
builder.Services.AddHttpClient<PaymentsClient>(c => c.BaseAddress = new Uri("https://payments"))
    .AddCorrelationIdPropagation()
    .AddIdempotencyKey()
    .AddStandardResilienceHandler();   // opcional, paquete Microsoft.Extensions.Http.Resilience
```

| Handler | Qué hace |
| --- | --- |
| `AddCorrelationIdPropagation()` | Agrega `X-Correlation-Id` con el valor de la petición actual, si la llamada no lo trae ya. |
| `AddIdempotencyKey()` | En métodos de `IdempotencyOptions.Methods` (POST y PATCH), agrega un `Idempotency-Key` nuevo si la llamada no lo trae. |

## Por qué la key se mantiene entre reintentos

La key se agrega al `HttpRequestMessage` la primera vez que pasa por el handler y solo si no existe. Los reintentos de Polly o de `AddStandardResilienceHandler` reenvían el mismo mensaje, así que el servicio destino recibe **la misma key en todos los intentos** y puede deduplicarlos.

## Key definida por el negocio

Si la operación ya tiene un identificador natural (un id de pedido, un id de mensaje), úsalo como key; el handler no la reemplaza:

```csharp
var request = new HttpRequestMessage(HttpMethod.Post, "/charges") { Content = JsonContent.Create(charge) };
request.Headers.Add("Idempotency-Key", $"charge-{order.Id}");
await client.SendAsync(request, ct);
```

Esto es lo recomendable cuando la llamada puede repetirse desde **otra** petición (por ejemplo, un reproceso), porque una key generada automáticamente sería distinta cada vez.

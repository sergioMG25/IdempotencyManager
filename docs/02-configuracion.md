# Configuración

La configuración tiene dos niveles. Las opciones globales se definen en `AddIdempotency()`; cada endpoint puede sobrescribir parte de ellas con `[Idempotent]` o `RequireIdempotency()`.

```csharp
builder.Services.AddIdempotency(
    options =>
    {
        options.Expiration = TimeSpan.FromHours(24);
        options.OnInProgress = InProgressMode.Conflict;
    },
    correlation =>
    {
        correlation.HeaderName = "X-Correlation-Id";
    });
```

Las opciones se validan al arrancar la aplicación: un `Expiration` o `LockTimeout` en cero, o un header vacío, detienen el arranque con un error claro.

## Opciones globales (`IdempotencyOptions`)

| Opción | Predeterminado | Descripción |
| --- | --- | --- |
| `IdempotencyKeyHeader` | `Idempotency-Key` | Header de donde se lee la key. |
| `ReplayedHeader` | `Idempotent-Replayed` | Header que se agrega con valor `true` a las respuestas repetidas. |
| `Expiration` | 24 h | Tiempo que se conserva una respuesta completada. Después, la misma key vuelve a ejecutar la operación. |
| `LockTimeout` | 30 s | Tiempo máximo que una petición en curso retiene la key. Si el proceso se cae, la key se libera sola al vencer. Debe ser mayor que la duración máxima de tus endpoints. |
| `OnCompleted` | `ReplayResponse` | Qué hacer con un reintento de una petición terminada. Ver tabla de modos. |
| `OnInProgress` | `Conflict` | Qué hacer con un reintento mientras la original sigue en curso. |
| `WaitTimeout` | 5 s | Espera máxima cuando `OnInProgress = Wait`. |
| `WaitPollInterval` | 100 ms | Cada cuánto se consulta el store mientras se espera. |
| `RetryAfter` | 1 s | Valor del header `Retry-After` en respuestas 409 y 202. |
| `OnBodyMismatch` | `UnprocessableEntity` | Qué responder si la misma key llega con otra petición. |
| `ReleaseKeyOnServerError` | `true` | Si es `true`, un 5xx no se guarda y el cliente puede reintentar. Si es `false`, el 5xx se repite como cualquier otra respuesta. |
| `RequireKey` | `true` | Si es `true`, un endpoint idempotente sin key responde 400. Si es `false`, se ejecuta sin protección. |
| `ApplyToAllEndpoints` | `false` | Protege todos los endpoints cuyo método esté en `Methods`, aunque no tengan `[Idempotent]`. |
| `Methods` | POST, PATCH | Métodos protegidos con `ApplyToAllEndpoints`, y a los que `AddIdempotencyKey()` agrega key en llamadas salientes. |
| `ScopeKeyByRoute` | `true` | Combina la key con método y ruta para que la misma key en dos endpoints no choque. |
| `ClientScopeResolver` | `null` | Función que aísla keys por cliente o tenant. Ver abajo. |
| `MaxKeyLength` | 255 | Una key más larga responde 400. |
| `MaxResponseBodySize` | 1 MB | Una respuesta más grande no se guarda y la key se libera. |
| `ExcludedResponseHeaders` | Date, Server, Transfer-Encoding, Connection, Content-Length, Set-Cookie, Keep-Alive | Headers que no se guardan ni se repiten. El header de CorrelationId tampoco se guarda nunca. |

### Modos

| Enum | Valor | Respuesta |
| --- | --- | --- |
| `CompletedRequestMode` | `ReplayResponse` | Status, headers y body originales, más `Idempotent-Replayed: true`. |
| | `ReturnLocation` | 303 See Other con el `Location` guardado. Si la respuesta original no tenía `Location`, se repite completa. |
| `InProgressMode` | `Conflict` | 409 Conflict con `Retry-After`. |
| | `Wait` | Espera hasta `WaitTimeout` a que termine y repite su respuesta. Si no termina a tiempo, 409. |
| | `Accepted` | 202 Accepted con `Retry-After`, sin body. Útil para operaciones largas. |
| `MismatchMode` | `UnprocessableEntity` | 422. |
| | `Conflict` | 409. |

### Aislar keys por cliente o tenant

Si dos clientes distintos pudieran generar la misma key, aíslalas por usuario:

```csharp
options.ClientScopeResolver = ctx =>
    ((HttpContext)ctx).User.FindFirst("sub")?.Value;
```

En ese caso `UseIdempotency()` debe ir después de `UseAuthentication()`.

## Sobrescritura por endpoint

Las propiedades que no asignes toman el valor global.

| Propiedad | Tipo | Equivale a |
| --- | --- | --- |
| `OnInProgress` | `InProgressMode` | `IdempotencyOptions.OnInProgress` |
| `OnCompleted` | `CompletedRequestMode` | `IdempotencyOptions.OnCompleted` |
| `OnBodyMismatch` | `MismatchMode` | `IdempotencyOptions.OnBodyMismatch` |
| `RequireKey` | `bool` | `IdempotencyOptions.RequireKey` |
| `ExpirationMinutes` | `int` (0 = global) | `IdempotencyOptions.Expiration` |
| `WaitTimeoutSeconds` | `int` (0 = global) | `IdempotencyOptions.WaitTimeout` |

Controlador:

```csharp
[Idempotent(OnInProgress = InProgressMode.Wait, WaitTimeoutSeconds = 10, ExpirationMinutes = 60)]
```

Minimal API:

```csharp
app.MapPost("/payments", Pay).RequireIdempotency(a =>
{
    a.OnInProgress = InProgressMode.Wait;
    a.OnBodyMismatch = MismatchMode.Conflict;
});
```

Excluir un endpoint cuando `ApplyToAllEndpoints = true`:

```csharp
[SkipIdempotency]                       // controlador o acción
app.MapPost("/webhooks", Handle).SkipIdempotency();   // minimal API
```

`[Idempotent]` también se puede poner sobre la clase del controlador para proteger todas sus acciones.

## Opciones de CorrelationId (`CorrelationIdOptions`)

| Opción | Predeterminado | Descripción |
| --- | --- | --- |
| `HeaderName` | `X-Correlation-Id` | Header de entrada, salida y llamadas salientes. |
| `IncludeInResponse` | `true` | Devuelve el id en la respuesta. |
| `UpdateTraceIdentifier` | `true` | Usa el id como `HttpContext.TraceIdentifier`. |
| `MaxLength` | 128 | Un valor más largo se reemplaza por uno nuevo. |
| `Generator` | GUID sin guiones | Función que genera ids nuevos. |

## Configuración desde appsettings.json

Las opciones son clases normales de `Microsoft.Extensions.Options`, así que se pueden enlazar a configuración:

```csharp
builder.Services.AddIdempotency(o => builder.Configuration.GetSection("Idempotency").Bind(o));
```

```json
{
  "Idempotency": {
    "Expiration": "1.00:00:00",
    "LockTimeout": "00:00:30",
    "OnInProgress": "Wait",
    "WaitTimeout": "00:00:05",
    "OnBodyMismatch": "UnprocessableEntity",
    "ReleaseKeyOnServerError": true
  }
}
```

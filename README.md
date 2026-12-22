# IdempotencyManager

Librería .NET 10 para agregar **idempotencia** (`Idempotency-Key`) y **trazabilidad** (`X-Correlation-Id`) a APIs ASP.NET Core con Clean Architecture, incluidas APIs que ya existen. Se integra solo con inyección de dependencias y dos middlewares; no depende de MediatR.

La documentación completa está en [`docs/`](docs/README.md): inicio rápido, configuración, stores, capa Application, CorrelationId, clientes HTTP, arquitectura, pruebas y preguntas frecuentes.

## Paquetes

| Paquete | Contenido |
| --- | --- |
| `IdempotencyManager.Core` | Contratos (`IIdempotencyStore`, `IIdempotencyService`), opciones, CorrelationId y store en memoria. Sin dependencia de ASP.NET Core. |
| `IdempotencyManager.AspNetCore` | Middleware de idempotencia, middleware de CorrelationId, `[Idempotent]`, `RequireIdempotency()` y handlers para `HttpClient`. |
| `IdempotencyManager.Redis` | Store de Redis (`SET NX` atómico + TTL). |
| `IdempotencyManager.SqlServer` | Store de SQL Server (ADO.NET, clave primaria como bloqueo). |
| `IdempotencyManager.Cosmos` | Store de Azure Cosmos DB (`CreateItem` atómico + TTL nativo). |

## Integración en una API existente

```csharp
// Program.cs
using IdempotencyManager.AspNetCore;
using IdempotencyManager.Redis;      // o .SqlServer / .Cosmos

builder.Services.AddIdempotency(options =>
{
    options.Expiration = TimeSpan.FromHours(24);
}).UseRedisStore(builder.Configuration.GetConnectionString("Redis")!);
// .UseSqlServerStore(cs)  .UseCosmosStore(cs)  .UseInMemoryStore()  .UseStore<MiStore>()

var app = builder.Build();
app.UseCorrelationId();   // al inicio del pipeline
// app.UseAuthentication(); app.UseAuthorization();
app.UseIdempotency();     // después de routing/autenticación

// Minimal API
app.MapPost("/orders", CreateOrder).RequireIdempotency();

// Controller
[Idempotent]
[HttpPost]
public IActionResult Create(CreateOrderRequest request) { ... }
```

Solo se protegen los endpoints marcados. Con `options.ApplyToAllEndpoints = true` se protegen todos los POST y PATCH, y `[SkipIdempotency]` / `.SkipIdempotency()` excluye alguno.

## Comportamiento

| Situación | Predeterminado | Opción |
| --- | --- | --- |
| Key nueva | Ejecuta el handler y guarda la respuesta | — |
| Reintento de una petición terminada | Repite status, headers y body con `Idempotent-Replayed: true` | `OnCompleted = ReturnLocation` → 303 con `Location` |
| Reintento mientras la primera sigue en curso | 409 Conflict con `Retry-After` | `OnInProgress = Wait` (espera `WaitTimeout`) o `Accepted` (202) |
| Misma key con otro body | 422 Unprocessable Entity | `OnBodyMismatch = Conflict` (409) |
| Respuesta 5xx o excepción | Se libera la key para permitir el reintento | `ReleaseKeyOnServerError = false` guarda el 5xx |
| Sin key en un endpoint idempotente | 400 Bad Request | `RequireKey = false` deja pasar sin protección |
| Proceso caído con la key tomada | La key se libera sola tras `LockTimeout` (30 s) | `LockTimeout` |

La key se combina con método y ruta (`ScopeKeyByRoute`), y opcionalmente con el cliente (`ClientScopeResolver`, por ejemplo el id del usuario), para que dos endpoints o dos clientes no choquen.

### Configuración por endpoint

```csharp
[Idempotent(OnInProgress = InProgressMode.Wait, WaitTimeoutSeconds = 10, ExpirationMinutes = 60)]

app.MapPost("/payments", Pay).RequireIdempotency(a =>
{
    a.OnInProgress = InProgressMode.Wait;
    a.OnBodyMismatch = MismatchMode.Conflict;
});
```

## Uso desde la capa Application

`IIdempotencyService` se inyecta en cualquier handler o caso de uso, sin ASP.NET Core:

```csharp
public sealed class CreateInvoiceHandler(IIdempotencyService idempotency)
{
    public Task<IdempotentResult<Invoice>> HandleAsync(CreateInvoiceCommand cmd, CancellationToken ct) =>
        idempotency.ExecuteAsync($"invoice:{cmd.IdempotencyKey}", cmd, _ => CreateAsync(cmd), cancellationToken: ct);
}
```

Lanza `IdempotencyConflictException` si la operación sigue en curso e `IdempotencyKeyMismatchException` si la key se usó con otra petición. Para workers sin ASP.NET Core use `services.AddIdempotencyCore().UseRedisStore(...)`.

## CorrelationId

- Se lee de `X-Correlation-Id`; si falta o es inválido se genera uno.
- Se devuelve en la respuesta, se usa como `TraceIdentifier`, se agrega al scope de logging (`CorrelationId`) y a la `Activity` actual.
- `ICorrelationIdAccessor` lo expone en cualquier capa.
- En llamadas salientes:

```csharp
builder.Services.AddHttpClient<PaymentsClient>()
    .AddCorrelationIdPropagation()   // reenvía X-Correlation-Id
    .AddIdempotencyKey()             // agrega Idempotency-Key estable entre reintentos
    .AddStandardResilienceHandler(); // opcional, Microsoft.Extensions.Http.Resilience
```

## Stores

Todos implementan `IIdempotencyStore`. Para otro almacenamiento, implemente la interfaz y regístrela con `UseStore<T>()`.

- **Redis**: `UseRedisStore(cs)` o, sin cadena, reutiliza el `IConnectionMultiplexer` registrado. Prefijo `idempotency:`.
- **SQL Server**: `UseSqlServerStore(cs)`. Crea la tabla `dbo.IdempotencyRecords` al primer uso (`AutoCreateTable`); el script está en `scripts/sqlserver-create-table.sql`. Llame a `PurgeExpiredAsync()` desde un job para limpiar registros vencidos.
- **Cosmos DB**: `UseCosmosStore(cs)` o reutiliza el `CosmosClient` registrado. Crea la base `idempotency` y el contenedor `records` (partición `/id`, TTL activo).
- **Memoria**: `UseInMemoryStore()`, solo para pruebas o una sola instancia.

## Compilar, probar y empaquetar

```bash
dotnet build
dotnet test

# Pruebas de los stores reales (opcionales)
export IDEMPOTENCY_TEST_REDIS="localhost:6379"
export IDEMPOTENCY_TEST_SQLSERVER="Server=localhost,1433;Database=Idempotency;User Id=sa;Password=...;TrustServerCertificate=True"
export IDEMPOTENCY_TEST_COSMOS="AccountEndpoint=https://localhost:8081/;AccountKey=..."
dotnet test

dotnet pack -c Release -o ./artifacts
```

La API de ejemplo está en `samples/IdempotencyManager.SampleApi` (`dotnet run` y luego `requests.http`). El store se elige con `Idempotency:Store` en `appsettings.json` (`Memory`, `Redis`, `SqlServer` o `Cosmos`).

`samples/IdempotencyManager.PaymentsDemo` muestra los problemas que resuelve la librería (respuestas perdidas, dobles clics, mensajes duplicados) con un solo comando y sin infraestructura: `dotnet run --project samples/IdempotencyManager.PaymentsDemo`. Ver su [README](samples/IdempotencyManager.PaymentsDemo/README.md).

# Documentación de IdempotencyManager

IdempotencyManager es una librería .NET 10 que evita que una operación se ejecute dos veces cuando un cliente reintenta con el mismo `Idempotency-Key`, y que propaga un `X-Correlation-Id` por toda la petición. Está pensada para APIs ASP.NET Core con Clean Architecture, incluidas APIs que ya existen.

| Documento | Qué contiene |
| --- | --- |
| [Inicio rápido](01-inicio-rapido.md) | Instalar e integrar la librería en una API existente en cinco minutos |
| [Configuración](02-configuracion.md) | Todas las opciones globales y por endpoint, con sus valores predeterminados |
| [Stores](03-stores.md) | Redis, SQL Server, Cosmos DB, memoria y cómo escribir un store propio |
| [Capa Application](04-capa-application.md) | Uso de `IIdempotencyService` desde casos de uso, sin ASP.NET Core ni MediatR |
| [CorrelationId](05-correlation-id.md) | Cómo se lee, genera, registra y propaga el CorrelationId |
| [Clientes HTTP](06-clientes-http.md) | Llamadas salientes con key estable y reintentos con Polly |
| [Arquitectura y garantías](07-arquitectura.md) | Flujo interno, estados, concurrencia y casos límite |
| [Pruebas y empaquetado](08-pruebas-y-empaquetado.md) | Ejecutar las pruebas, probar los stores reales y generar los NuGet |
| [Preguntas frecuentes](09-faq.md) | Problemas comunes y cómo resolverlos |

## Paquetes

| Paquete | Depende de | Úsalo cuando |
| --- | --- | --- |
| `IdempotencyManager.Core` | Solo `Microsoft.Extensions.*` | Siempre (lo traen los demás). Workers o librerías sin HTTP. |
| `IdempotencyManager.AspNetCore` | Core + ASP.NET Core | Tu proyecto es una API web. |
| `IdempotencyManager.Redis` | Core + StackExchange.Redis | Guardas las keys en Redis. |
| `IdempotencyManager.SqlServer` | Core + Microsoft.Data.SqlClient | Guardas las keys en SQL Server. |
| `IdempotencyManager.Cosmos` | Core + Microsoft.Azure.Cosmos | Guardas las keys en Cosmos DB. |

## Dónde va cada pieza en Clean Architecture

| Capa | Pieza de la librería |
| --- | --- |
| Presentación (API) | `AddIdempotency()`, `UseCorrelationId()`, `UseIdempotency()`, `[Idempotent]`, `RequireIdempotency()` |
| Application | `IIdempotencyService`, `ICorrelationIdAccessor` (solo interfaces del paquete Core) |
| Infraestructura | `UseRedisStore()`, `UseSqlServerStore()`, `UseCosmosStore()` o tu `IIdempotencyStore` |
| Dominio | Nada. La librería no toca el dominio. |

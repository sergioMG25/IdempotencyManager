# Demo de pagos

Una tienda cobra a través de una API de pagos mientras la red y los usuarios se portan mal. La demo levanta la API en un puerto local libre, ejecuta seis escenarios y comprueba cuántas veces se cobró de verdad. No necesita Redis, base de datos ni Docker.

Desde la raíz del repositorio:

```bash
dotnet run --project samples/IdempotencyManager.PaymentsDemo
```

El proceso termina con código 0 si todos los escenarios pasan y 1 si alguno falla.

| Escenario | Qué resuelve | Pieza de la librería |
| --- | --- | --- |
| 1. Respuesta perdida | El servidor cobró, pero el cliente no se enteró y reintenta | `AddIdempotencyKey()` + `AddStandardResilienceHandler()`, `AddCorrelationIdPropagation()` |
| 2. Cinco clics simultáneos | Todos reciben el mismo pago | `OnInProgress = InProgressMode.Wait` |
| 3. Misma key, otro importe | Se rechaza con 422 | `OnBodyMismatch` (predeterminado) |
| 4. Fallo 503 del procesador | La key se libera y el reintento cobra | `ReleaseKeyOnServerError` (predeterminado) |
| 5. Dos comercios, misma key | Cada uno tiene su pago | `ClientScopeResolver` |
| 6. Mensaje de cola duplicado | Se envía un solo correo | `AddIdempotencyCore()` + `IIdempotencyService` |

## Estructura

| Carpeta | Contenido |
| --- | --- |
| `Api/` | API de pagos protegida y procesador de tarjetas simulado |
| `Client/` | Cliente tipado con reintentos, y el handler que simula la pérdida de la respuesta |
| `Worker/` | Consumidor de mensajes sin ASP.NET Core |
| `DemoRunner.cs` | Los seis escenarios |

Para verla fallar, comenta `app.UseIdempotency()` en `Api/PaymentsApi.cs` y vuelve a ejecutarla: aparecen los cobros duplicados.

## Antes de llevarlo a producción

- Cambia `UseInMemoryStore()` por Redis, SQL Server o Cosmos DB si hay más de una instancia.
- Resuelve el cliente desde la identidad autenticada, no desde el header `X-Client-Id`, que cualquiera puede falsificar.

# Arquitectura y garantías

## Flujo de una petición

```mermaid
flowchart TD
    A[Petición] --> B[UseCorrelationId]
    B --> C{¿Endpoint idempotente?}
    C -- No --> H[Endpoint]
    C -- Sí --> D{¿Trae Idempotency-Key?}
    D -- No --> E[400 o se ejecuta sin protección]
    D -- Sí --> F[Hash de método + ruta + query + body]
    F --> G{Store: TryAdd}
    G -- Tomada --> H2[Ejecuta el endpoint con la respuesta en buffer]
    H2 --> I{¿5xx, excepción o body > límite?}
    I -- Sí --> J[Libera la key]
    I -- No --> K[Guarda la respuesta como Completed]
    G -- Ya existe --> L{Estado del registro}
    L -- Otro hash --> M[422 o 409]
    L -- Completed --> N[Repite la respuesta o 303]
    L -- InProgress --> O[409, espera o 202]
```

## Estados de una key

| Estado | Expira en | Se llega | Se sale |
| --- | --- | --- | --- |
| (no existe) | — | Inicio, `RemoveAsync`, o al vencer | `TryAddAsync` exitoso |
| `InProgress` | `LockTimeout` (30 s) | La primera petición toma la key | `CompleteAsync`, `RemoveAsync` o vencimiento |
| `Completed` | `Expiration` (24 h) | La operación terminó con 2xx, 3xx o 4xx | Vencimiento |

## Cómo se forma la key almacenada

```
[cliente] | [MÉTODO /ruta] | [Idempotency-Key]
```

- `cliente` solo si `ClientScopeResolver` devuelve un valor.
- `MÉTODO /ruta` solo si `ScopeKeyByRoute = true` (predeterminado). Usa la ruta real (`/orders/42`), no la plantilla.
- SQL Server y Cosmos guardan el SHA-256 de esta cadena como identificador.

## Hash de la petición

SHA-256 de método, ruta, query string y body completo. Si un reintento cambia cualquiera de ellos, se considera una petición distinta con la misma key (422 por defecto). Los headers no forman parte del hash.

## Garantías

| Garantía | Cómo se logra |
| --- | --- |
| Una sola ejecución por key mientras el registro está vigente | La toma de la key es atómica en cada store (`SET NX`, PK de SQL, `CreateItem` de Cosmos, `lock` en memoria). |
| Una caída no bloquea la key para siempre | El bloqueo `InProgress` vence tras `LockTimeout`. |
| Un error no queda guardado como resultado final | Excepciones y 5xx (configurable) liberan la key. |
| La respuesta llega aunque el store falle al guardar | El error se registra en logs y la respuesta se envía igual; la key se libera sola al vencer `LockTimeout`. |

## Límites conocidos

- **Endpoints más largos que `LockTimeout`.** Si un endpoint tarda más que `LockTimeout`, el bloqueo vence y un reintento podría ejecutar la operación otra vez. Ajusta `LockTimeout` por encima del tiempo máximo de tus endpoints.
- **Respuestas en streaming.** La respuesta se guarda en memoria antes de enviarse, así que no conviene marcar como idempotentes endpoints que hacen streaming (SSE, descargas grandes). Las respuestas mayores a `MaxResponseBodySize` no se guardan.
- **Efectos fuera de la transacción.** La librería evita la doble ejecución del endpoint, pero no hace transaccional la lógica interna. Si el endpoint escribe en la base y luego falla, la key se libera y el reintento vuelve a ejecutar; la lógica debe tolerarlo o usar su propia transacción.
- **Store en memoria con varias réplicas.** No protege entre instancias. Usa Redis, SQL Server o Cosmos DB en producción.

## Orden de los middlewares

```csharp
app.UseCorrelationId();     // 1. Todo lo demás ve el CorrelationId
app.UseExceptionHandler();  // 2. Si lo usas
app.UseRouting();           // 3. Implícito en minimal hosting
app.UseAuthentication();    // 4. Necesario si ClientScopeResolver usa el usuario
app.UseAuthorization();
app.UseIdempotency();       // 5. Justo antes de los endpoints
app.MapControllers();
```

Si `UseIdempotency()` va antes de `UseAuthorization()`, una petición rechazada por autorización (403) se guardaría como resultado de esa key. Ponerlo después evita gastar keys en peticiones no autorizadas.

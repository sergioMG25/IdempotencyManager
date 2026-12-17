# Preguntas frecuentes

### La aplicación falla al arrancar con "No se configuró un store de idempotencia"

Falta encadenar un store después de `AddIdempotency()`: `.UseRedisStore(...)`, `.UseSqlServerStore(...)`, `.UseCosmosStore(...)` o `.UseInMemoryStore()`.

### El endpoint se ejecuta dos veces aunque mando la misma key

Revisa, en orden:

1. Que el endpoint tenga `[Idempotent]` o `.RequireIdempotency()`, o que `ApplyToAllEndpoints` esté activo.
2. Que `app.UseIdempotency()` esté registrado y vaya **después** de `UseRouting()` si lo llamas explícitamente.
3. Que no uses el store en memoria con varias réplicas.
4. Que la primera respuesta no haya sido un 5xx: por defecto, los 5xx liberan la key.
5. Que la ruta sea la misma: con `ScopeKeyByRoute`, `/orders` y `/orders/` son rutas distintas.

### Recibo 422 en un reintento legítimo

El body del reintento no es idéntico byte por byte al original. Pasa cuando el cliente regenera el JSON con otro orden de propiedades, otra fecha o espacios distintos. El cliente debe reenviar exactamente el mismo contenido, o puedes cambiar a `OnBodyMismatch = Conflict` si prefieres 409.

### Recibo 409 aunque la primera petición ya terminó

Puede pasar si la primera petición tardó más que `LockTimeout` y el reintento llegó justo cuando se estaba guardando. Aumenta `LockTimeout` o usa `OnInProgress = Wait` en ese endpoint.

### ¿Cada cuánto debo limpiar SQL Server?

Una vez por hora o por día con `PurgeExpiredAsync()` es suficiente. Redis y Cosmos DB se limpian solos con su TTL.

### ¿Puedo usar la misma key para operaciones distintas?

Con `ScopeKeyByRoute = true` (predeterminado), la misma key en dos rutas distintas no choca. Dentro de la misma ruta, una key representa una sola operación.

### ¿Se puede usar con GET o DELETE?

Sí, marcando el endpoint con `[Idempotent]`; el atributo aplica a cualquier método. GET y DELETE ya son idempotentes por definición HTTP, así que normalmente no hace falta.

### ¿Cómo veo qué petición original generó una respuesta repetida?

El registro en el store guarda el `CorrelationId` de la petición original. En SQL Server está en la columna `CorrelationId`; en Redis y Cosmos, en el JSON del registro.
